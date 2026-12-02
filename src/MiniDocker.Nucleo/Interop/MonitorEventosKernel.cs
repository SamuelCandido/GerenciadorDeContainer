using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MiniDocker.Nucleo.Interop;

public enum TipoEventoKernel : uint
{
    LimiteDeProcessos = 3,
    GrupoVazio = 4,
    NovoProcesso = 6,
    FimDeProcesso = 7,
    FimAnormal = 8,
    LimiteDeMemoria = 9,
    LimiteDeMemoriaGrupo = 10
}

public sealed record EventoKernel(TipoEventoKernel Tipo, int Pid, int? CodigoSaida)
{
    public bool EhErro
    {
        get
        {
            return Tipo == TipoEventoKernel.FimAnormal
                || Tipo == TipoEventoKernel.LimiteDeMemoria
                || Tipo == TipoEventoKernel.LimiteDeMemoriaGrupo
                || Tipo == TipoEventoKernel.LimiteDeProcessos;
        }
    }

    public string Descricao
    {
        get
        {
            switch (Tipo)
            {
                case TipoEventoKernel.LimiteDeProcessos:
                    return "limite de processos atingido: criacao de processo recusada";
                case TipoEventoKernel.LimiteDeMemoria:
                    return "limite de memoria atingido pelo processo " + Pid;
                case TipoEventoKernel.LimiteDeMemoriaGrupo:
                    return "limite de memoria do container atingido";
                case TipoEventoKernel.FimAnormal:
                    return "processo " + Pid + " terminou com falha: " + CodigosSaida.Descrever(CodigoSaida);
                case TipoEventoKernel.NovoProcesso:
                    return "processo " + Pid + " criado";
                case TipoEventoKernel.FimDeProcesso:
                    return "processo " + Pid + " terminou";
                default:
                    return Tipo.ToString();
            }
        }
    }
}

// Le eventos do Job Object por uma porta de conclusao (I/O Completion Port).
public sealed class MonitorEventosKernel : IDisposable
{
    private const uint Encerrar = 0xFFFFFFFF;
    private const uint ConsultaLimitada = 0x1000;
    private static readonly IntPtr HandleInvalido = new IntPtr(-1);

    private readonly IntPtr porta;
    private readonly Thread leitor;

    internal MonitorEventosKernel(SafeJobHandle trabalho, Action<EventoKernel> aoReceber)
    {
        porta = NativeMethods.CreateIoCompletionPort(HandleInvalido, IntPtr.Zero, IntPtr.Zero, 1);
        if (porta == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel criar a porta de conclusao.");
        }

        var associacao = new JOBOBJECT_ASSOCIATE_COMPLETION_PORT
        {
            CompletionKey = IntPtr.Zero,
            CompletionPort = porta
        };

        if (!NativeMethods.SetInformationJobObject(
                trabalho, ClasseInformacaoTrabalho.PortaDeConclusao, ref associacao,
                (uint)Marshal.SizeOf<JOBOBJECT_ASSOCIATE_COMPLETION_PORT>()))
        {
            var erro = Marshal.GetLastWin32Error();
            NativeMethods.CloseHandle(porta);
            throw new Win32Exception(erro, "Nao foi possivel associar a porta de conclusao ao Job Object.");
        }

        leitor = new Thread(() => Ler(aoReceber))
        {
            IsBackground = true,
            Name = "minidocker-eventos"
        };
        leitor.Start();
    }

    private void Ler(Action<EventoKernel> aoReceber)
    {
        while (NativeMethods.GetQueuedCompletionStatus(porta, out var mensagem, out _, out var pid, uint.MaxValue))
        {
            if (mensagem == Encerrar)
            {
                return;
            }

            if (!Enum.IsDefined(typeof(TipoEventoKernel), mensagem))
            {
                continue;
            }

            var tipo = (TipoEventoKernel)mensagem;
            int? codigo = tipo == TipoEventoKernel.FimAnormal ? LerCodigoSaida((int)pid) : null;

            try
            {
                aoReceber(new EventoKernel(tipo, (int)pid, codigo));
            }
            catch (Exception)
            {
                // Nao derruba o shim se falhar ao gravar o evento.
            }
        }
    }

    private static int? LerCodigoSaida(int pid)
    {
        var processo = NativeMethods.OpenProcess(ConsultaLimitada, false, pid);
        if (processo == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (NativeMethods.GetExitCodeProcess(processo, out var codigo))
            {
                return unchecked((int)codigo);
            }

            return null;
        }
        finally
        {
            NativeMethods.CloseHandle(processo);
        }
    }

    public void Dispose()
    {
        NativeMethods.PostQueuedCompletionStatus(porta, Encerrar, IntPtr.Zero, IntPtr.Zero);
        leitor.Join(TimeSpan.FromSeconds(2));
        NativeMethods.CloseHandle(porta);
    }
}

public static class CodigosSaida
{
    public static string Descrever(int? codigo)
    {
        if (!codigo.HasValue)
        {
            return "codigo desconhecido";
        }

        switch (codigo.Value)
        {
            case 0:
                return "0 (sucesso)";
            case 137:
                return "137 (encerrado pelo stop)";
            case unchecked((int)0xC0000005):
                return "0xC0000005 (violacao de acesso a memoria)";
            case unchecked((int)0xC00000FD):
                return "0xC00000FD (estouro de pilha)";
            case unchecked((int)0xC0000017):
                return "0xC0000017 (sem memoria)";
            case unchecked((int)0xC000013A):
                return "0xC000013A (interrompido com Ctrl+C)";
            case unchecked((int)0xC0000409):
                return "0xC0000409 (falha detectada pelo proprio programa)";
            case unchecked((int)0xC0000135):
                return "0xC0000135 (DLL nao encontrada)";
            default:
                if (codigo.Value < 0)
                {
                    return string.Format("0x{0:X8}", codigo.Value);
                }

                return codigo.Value.ToString();
        }
    }

    public static bool EhFalha(int codigo)
    {
        return (codigo & unchecked((int)0xC0000000)) == unchecked((int)0xC0000000);
    }
}
