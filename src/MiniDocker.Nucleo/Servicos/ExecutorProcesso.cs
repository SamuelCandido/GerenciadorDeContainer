using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MiniDocker.Nucleo.Interop;
using MiniDocker.Nucleo.Modelos;

namespace MiniDocker.Nucleo.Servicos;

internal sealed record ResultadoExecucao(int CodigoSaida, ContabilidadeTrabalho Contabilidade);

// Lanca cmd.exe dentro do Job Object: CreateProcess(suspenso) -> Assign -> Resume.
internal static class ExecutorProcesso
{
    private const uint AcessoLeitura = 0x80000000;
    private const uint CompartilharTudo = 0x3;
    private const uint AbrirExistente = 3;

    // Evita que outro processo herde a ponta do pipe durante a criacao.
    private static readonly object TravaCriacao = new object();

    static ExecutorProcesso()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static ResultadoExecucao Executar(
        ObjetoTrabalho trabalho,
        string comando,
        string caminhoRootFs,
        IReadOnlyDictionary<string, string> ambiente,
        Action<string>? saida,
        bool confinado,
        Action<int>? aoIniciar = null)
    {
        SafeFileHandle? leitura = null;
        ProcessoNativo processo;

        using (var token = confinado ? IntegridadeBaixa.CriarToken() : null)
        {
            lock (TravaCriacao)
            {
                SafeFileHandle? escrita = null;
                SafeFileHandle? entrada = null;
                try
                {
                    if (saida != null)
                    {
                        var pipe = CriarPipe();
                        leitura = pipe.Leitura;
                        escrita = pipe.Escrita;
                        entrada = AbrirNul();
                    }

                    processo = Criar(comando, caminhoRootFs, ambiente, token, escrita, entrada);
                }
                catch
                {
                    if (leitura != null)
                    {
                        leitura.Dispose();
                    }

                    throw;
                }
                finally
                {
                    if (escrita != null)
                    {
                        escrita.Dispose();
                    }

                    if (entrada != null)
                    {
                        entrada.Dispose();
                    }
                }
            }
        }

        using (processo)
        {
            Thread? leitor = null;
            try
            {
                trabalho.Atribuir(processo.Handle);
                if (aoIniciar != null)
                {
                    aoIniciar(processo.Id);
                }

                if (saida != null)
                {
                    leitor = IniciarLeitura(leitura!, saida);
                }

                processo.Retomar();
            }
            catch
            {
                processo.Encerrar();
                if (leitura != null)
                {
                    leitura.Dispose();
                }

                throw;
            }

            var codigoSaida = processo.AguardarSaida();

            // Encerra netos antes de esperar o fim do pipe.
            trabalho.EncerrarRestantes();
            var contabilidade = trabalho.Contabilizar();

            if (leitor != null)
            {
                leitor.Join();
            }

            return new ResultadoExecucao(codigoSaida, contabilidade);
        }
    }

    public static int ExecutarAnexado(
        ObjetoTrabalho trabalho,
        string comando,
        string caminhoRootFs,
        IReadOnlyDictionary<string, string> ambiente,
        bool confinado)
    {
        ProcessoNativo processo;
        using (var token = confinado ? IntegridadeBaixa.CriarToken() : null)
        {
            processo = Criar(comando, caminhoRootFs, ambiente, token, null, null);
        }

        using (processo)
        {
            try
            {
                trabalho.Atribuir(processo.Handle);
                processo.Retomar();
            }
            catch
            {
                processo.Encerrar();
                throw;
            }

            return processo.AguardarSaida();
        }
    }

    private static ProcessoNativo Criar(
        string comando,
        string caminhoRootFs,
        IReadOnlyDictionary<string, string> ambiente,
        SafeKernelHandle? token,
        SafeFileHandle? saida,
        SafeFileHandle? entrada)
    {
        var raizWindows = RaizWindows();
        var cmd = Path.Combine(raizWindows, "System32", "cmd.exe");
        var linhaComando = "\"" + cmd + "\" /s /c \"" + comando + "\"";

        return ProcessoNativo.CriarSuspenso(
            cmd, linhaComando, caminhoRootFs, MontarAmbiente(raizWindows, caminhoRootFs, ambiente),
            token, saida, entrada);
    }

    // Isola o ambiente: nao herda variaveis do host.
    private static Dictionary<string, string> MontarAmbiente(
        string raizWindows,
        string caminhoRootFs,
        IReadOnlyDictionary<string, string> ambiente)
    {
        var resultado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = raizWindows,
            ["ComSpec"] = Path.Combine(raizWindows, "System32", "cmd.exe"),
            ["Path"] = Path.Combine(raizWindows, "System32") + ";" + raizWindows,
            ["TEMP"] = caminhoRootFs,
            ["TMP"] = caminhoRootFs
        };

        foreach (var par in ambiente)
        {
            resultado[par.Key] = par.Value;
        }

        return resultado;
    }

    private static string RaizWindows()
    {
        return Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
    }

    private static (SafeFileHandle Leitura, SafeFileHandle Escrita) CriarPipe()
    {
        var atributos = AtributosHerdaveis();
        if (!NativeMetodosProcesso.CreatePipe(out var leitura, out var escrita, ref atributos, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel criar o pipe de saida.");
        }

        NativeMetodosProcesso.SetHandleInformation(leitura, NativeMetodosProcesso.HandleFlagInherit, 0);
        return (leitura, escrita);
    }

    private static SafeFileHandle AbrirNul()
    {
        var atributos = AtributosHerdaveis();
        var handle = NativeMetodosProcesso.CreateFileW(
            "NUL", AcessoLeitura, CompartilharTudo, ref atributos, AbrirExistente, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel abrir NUL.");
        }

        return handle;
    }

    private static SECURITY_ATTRIBUTES AtributosHerdaveis()
    {
        return new SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
            bInheritHandle = 1
        };
    }

    private static Thread IniciarLeitura(SafeFileHandle leitura, Action<string> saida)
    {
        var leitor = new Thread(() =>
        {
            using (var fluxo = new FileStream(leitura, FileAccess.Read, 4096, false))
            using (var texto = new StreamReader(fluxo, CodificacaoConsole()))
            {
                string? linha;
                while ((linha = texto.ReadLine()) != null)
                {
                    saida(linha);
                }
            }
        });
        leitor.IsBackground = true;
        leitor.Name = "minidocker-saida";
        leitor.Start();
        return leitor;
    }

    private static Encoding CodificacaoConsole()
    {
        var pagina = NativeMetodosProcesso.GetConsoleOutputCP();
        if (pagina == 0)
        {
            pagina = NativeMetodosProcesso.GetOEMCP();
        }

        try
        {
            return Encoding.GetEncoding((int)pagina);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }
}
