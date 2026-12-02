using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MiniDocker.Nucleo.Interop;

// Cria o processo suspenso para entrar no Job Object antes de executar.
internal sealed class ProcessoNativo : IDisposable
{
    private readonly SafeKernelHandle thread;

    private ProcessoNativo(PROCESS_INFORMATION informacao)
    {
        Handle = new SafeKernelHandle(informacao.hProcess);
        thread = new SafeKernelHandle(informacao.hThread);
        Id = informacao.dwProcessId;
    }

    public SafeKernelHandle Handle { get; }

    public int Id { get; }

    public static ProcessoNativo CriarSuspenso(
        string aplicacao,
        string linhaComando,
        string diretorio,
        IReadOnlyDictionary<string, string> ambiente,
        SafeKernelHandle? token,
        SafeFileHandle? saida,
        SafeFileHandle? entrada)
    {
        var inicio = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        var sinalizadores = NativeMetodosProcesso.CreateSuspended | NativeMetodosProcesso.CreateUnicodeEnvironment;
        var redirecionar = saida != null;

        if (redirecionar)
        {
            inicio.dwFlags = NativeMetodosProcesso.StartfUseStdHandles;
            inicio.hStdInput = entrada != null ? entrada.DangerousGetHandle() : IntPtr.Zero;
            inicio.hStdOutput = saida!.DangerousGetHandle();
            inicio.hStdError = saida.DangerousGetHandle();
            sinalizadores |= NativeMetodosProcesso.CreateNoWindow;
        }

        var comando = new StringBuilder(linhaComando, linhaComando.Length + 1);
        var blocoAmbiente = IntPtr.Zero;
        var desktop = IntPtr.Zero;

        try
        {
            blocoAmbiente = Marshal.StringToHGlobalUni(MontarBlocoAmbiente(ambiente));
            if (token != null)
            {
                // Evita erro 0xC0000142 em processos Low que carregam user32/CLR.
                desktop = Marshal.StringToHGlobalUni(string.Empty);
                inicio.lpDesktop = desktop;
            }

            PROCESS_INFORMATION informacao;
            bool criado;
            if (token == null)
            {
                criado = NativeMetodosProcesso.CreateProcessW(
                    aplicacao, comando, IntPtr.Zero, IntPtr.Zero, redirecionar, sinalizadores,
                    blocoAmbiente, diretorio, ref inicio, out informacao);
            }
            else
            {
                criado = NativeMetodosProcesso.CreateProcessAsUserW(
                    token, aplicacao, comando, IntPtr.Zero, IntPtr.Zero, redirecionar, sinalizadores,
                    blocoAmbiente, diretorio, ref inicio, out informacao);
            }

            if (!criado)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel criar o processo do container.");
            }

            return new ProcessoNativo(informacao);
        }
        finally
        {
            Marshal.FreeHGlobal(blocoAmbiente);
            Marshal.FreeHGlobal(desktop);
        }
    }

    public void Retomar()
    {
        if (NativeMetodosProcesso.ResumeThread(thread) == uint.MaxValue)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel retomar o processo.");
        }
    }

    public void Encerrar(uint codigoSaida = 1)
    {
        NativeMetodosProcesso.TerminateProcess(Handle, codigoSaida);
    }

    public int AguardarSaida()
    {
        NativeMetodosProcesso.WaitForSingleObject(Handle, NativeMetodosProcesso.Infinito);
        if (!NativeMetodosProcesso.GetExitCodeProcess(Handle, out var codigo))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel ler o codigo de saida.");
        }

        return unchecked((int)codigo);
    }

    public void Dispose()
    {
        thread.Dispose();
        Handle.Dispose();
    }

    private static string MontarBlocoAmbiente(IReadOnlyDictionary<string, string> ambiente)
    {
        var bloco = new StringBuilder();
        var ordenado = ambiente.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var par in ordenado)
        {
            bloco.Append(par.Key).Append('=').Append(par.Value).Append('\0');
        }

        if (bloco.Length == 0)
        {
            bloco.Append('\0');
        }

        return bloco.ToString();
    }
}
