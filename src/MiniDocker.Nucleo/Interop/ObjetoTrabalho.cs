using System.ComponentModel;
using System.Runtime.InteropServices;
using MiniDocker.Nucleo.Modelos;

namespace MiniDocker.Nucleo.Interop;

// Controla um Job Object do Windows: limites, restricoes de UI e contabilidade do grupo.
public sealed class ObjetoTrabalho : IDisposable
{
    private const long UnidadesPorMilissegundo = 10_000;
    private const int ErroArquivoNaoEncontrado = 2;
    private const int ErroJaExiste = 183;
    private const uint AcessoTotal = 0x1F001F;

    private readonly SafeJobHandle handle;

    public ObjetoTrabalho(LimitesRecursos limites, string? nome = null)
    {
        if (limites == null)
        {
            throw new ArgumentNullException(nameof(limites));
        }

        limites.Validar();

        handle = NativeMethods.CreateJobObjectW(IntPtr.Zero, nome);
        if (handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel criar o Job Object do container.");
        }

        // CreateJobObject retorna o objeto existente quando o nome ja existe.
        if (nome != null && Marshal.GetLastWin32Error() == ErroJaExiste)
        {
            handle.Dispose();
            throw new InvalidOperationException("O container ja esta em execucao.");
        }

        AplicarLimitesEstendidos(limites);
        AplicarLimiteCpu(limites);
        AplicarRestricoesUI();
    }

    private ObjetoTrabalho(SafeJobHandle handle)
    {
        this.handle = handle;
    }

    public static ObjetoTrabalho? Abrir(string nome)
    {
        var handleJob = NativeMethods.OpenJobObjectW(AcessoTotal, false, nome);
        if (!handleJob.IsInvalid)
        {
            return new ObjetoTrabalho(handleJob);
        }

        var erro = Marshal.GetLastWin32Error();
        handleJob.Dispose();
        if (erro == ErroArquivoNaoEncontrado)
        {
            return null;
        }

        throw new Win32Exception(erro, "Nao foi possivel abrir o Job Object '" + nome + "'.");
    }

    public static bool Existe(string nome)
    {
        using (var trabalho = Abrir(nome))
        {
            return trabalho != null;
        }
    }

    private void AplicarRestricoesUI()
    {
        var informacao = new JOBOBJECT_BASIC_UI_RESTRICTIONS
        {
            UIRestrictionsClass = (uint)(
                RestricoesUI.Handles |
                RestricoesUI.LerAreaTransferencia |
                RestricoesUI.EscreverAreaTransferencia |
                RestricoesUI.ParametrosDoSistema |
                RestricoesUI.ConfiguracoesDeVideo |
                RestricoesUI.AtomsGlobais |
                RestricoesUI.Desktop |
                RestricoesUI.DesligarWindows)
        };

        if (!NativeMethods.SetInformationJobObject(
                handle,
                ClasseInformacaoTrabalho.RestricoesUIBasicas,
                ref informacao,
                (uint)Marshal.SizeOf<JOBOBJECT_BASIC_UI_RESTRICTIONS>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel aplicar as restricoes de interface.");
        }
    }

    internal void Atribuir(SafeKernelHandle processo)
    {
        if (!NativeMethods.AssignProcessToJobObject(handle, processo.DangerousGetHandle()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel atribuir o processo ao Job Object.");
        }
    }

    public ContabilidadeTrabalho Contabilizar()
    {
        if (!NativeMethods.QueryInformationJobObject(
                handle,
                ClasseInformacaoTrabalho.ContabilidadeBasica,
                out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION contabilidade,
                (uint)Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(),
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel consultar a contabilidade do Job Object.");
        }

        if (!NativeMethods.QueryInformationJobObject(
                handle,
                ClasseInformacaoTrabalho.LimitesEstendidos,
                out JOBOBJECT_EXTENDED_LIMIT_INFORMATION limites,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(),
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel consultar o pico de memoria do Job Object.");
        }

        var tempoTotal = contabilidade.TotalUserTime + contabilidade.TotalKernelTime;

        return new ContabilidadeTrabalho(
            (double)tempoTotal / UnidadesPorMilissegundo,
            (long)limites.PeakJobMemoryUsed,
            (int)contabilidade.TotalProcesses,
            contabilidade.TotalPageFaultCount,
            (int)contabilidade.ActiveProcesses);
    }

    public MonitorEventosKernel MonitorarEventos(Action<EventoKernel> aoReceber)
    {
        return new MonitorEventosKernel(handle, aoReceber);
    }

    public void Encerrar(int codigoSaida = 1)
    {
        if (!NativeMethods.TerminateJobObject(handle, (uint)codigoSaida))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel encerrar o Job Object.");
        }
    }

    // Encerra processos restantes mantendo o handle aberto ate atualizar o registro.
    public void EncerrarRestantes()
    {
        NativeMethods.TerminateJobObject(handle, 1);
    }

    public void Dispose()
    {
        handle.Dispose();
    }

    private void AplicarLimitesEstendidos(LimitesRecursos limites)
    {
        var informacao = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();

        // Garante que nenhum processo sobreviva quando o container acabar.
        var sinalizadores = LimitFlags.KillOnJobClose;

        if (limites.MemoriaMaximaBytes.HasValue)
        {
            var memoria = limites.MemoriaMaximaBytes.Value;
            sinalizadores |= LimitFlags.MemoriaPorProcesso | LimitFlags.MemoriaDoTrabalho;
            informacao.ProcessMemoryLimit = new UIntPtr((ulong)memoria);
            informacao.JobMemoryLimit = new UIntPtr((ulong)memoria);
        }

        if (limites.ProcessosMaximos.HasValue)
        {
            sinalizadores |= LimitFlags.ProcessosAtivos;
            informacao.BasicLimitInformation.ActiveProcessLimit = (uint)limites.ProcessosMaximos.Value;
        }

        informacao.BasicLimitInformation.LimitFlags = (uint)sinalizadores;

        if (!NativeMethods.SetInformationJobObject(
                handle,
                ClasseInformacaoTrabalho.LimitesEstendidos,
                ref informacao,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel aplicar os limites de memoria e de processos.");
        }
    }

    private void AplicarLimiteCpu(LimitesRecursos limites)
    {
        if (!limites.PercentualMaximoCpu.HasValue)
        {
            return;
        }

        var informacao = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
        {
            ControlFlags = (uint)(CpuRateFlags.Habilitado | CpuRateFlags.TetoRigido),
            CpuRate = (uint)(limites.PercentualMaximoCpu.Value * 100)
        };

        if (!NativeMethods.SetInformationJobObject(
                handle,
                ClasseInformacaoTrabalho.ControleTaxaCpu,
                ref informacao,
                (uint)Marshal.SizeOf<JOBOBJECT_CPU_RATE_CONTROL_INFORMATION>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Nao foi possivel aplicar o limite de CPU.");
        }
    }
}
