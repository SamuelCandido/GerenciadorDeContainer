using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MiniDocker.Nucleo.Interop;

// Handle de Job Object fechado automaticamente no Dispose.
internal sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private SafeJobHandle() : base(true)
    {
    }

    protected override bool ReleaseHandle()
    {
        return NativeMethods.CloseHandle(handle);
    }
}

internal enum ClasseInformacaoTrabalho
{
    ContabilidadeBasica = 1,
    RestricoesUIBasicas = 4,
    PortaDeConclusao = 7,
    LimitesEstendidos = 9,
    ControleTaxaCpu = 15
}

// Restricoes de interface impostas pelo kernel ao grupo.
[Flags]
internal enum RestricoesUI : uint
{
    Handles = 0x00000001,
    LerAreaTransferencia = 0x00000002,
    EscreverAreaTransferencia = 0x00000004,
    ParametrosDoSistema = 0x00000008,
    ConfiguracoesDeVideo = 0x00000010,
    AtomsGlobais = 0x00000020,
    Desktop = 0x00000040,
    DesligarWindows = 0x00000080
}

[Flags]
internal enum LimitFlags : uint
{
    ProcessosAtivos = 0x00000008,
    MemoriaPorProcesso = 0x00000100,
    MemoriaDoTrabalho = 0x00000200,
    KillOnJobClose = 0x00002000
}

[Flags]
internal enum CpuRateFlags : uint
{
    Habilitado = 0x00000001,
    TetoRigido = 0x00000004
}

[StructLayout(LayoutKind.Sequential)]
internal struct IO_COUNTERS
{
    public ulong ReadOperationCount;
    public ulong WriteOperationCount;
    public ulong OtherOperationCount;
    public ulong ReadTransferCount;
    public ulong WriteTransferCount;
    public ulong OtherTransferCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_BASIC_LIMIT_INFORMATION
{
    public long PerProcessUserTimeLimit;
    public long PerJobUserTimeLimit;
    public uint LimitFlags;
    public UIntPtr MinimumWorkingSetSize;
    public UIntPtr MaximumWorkingSetSize;
    public uint ActiveProcessLimit;
    public UIntPtr Affinity;
    public uint PriorityClass;
    public uint SchedulingClass;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
{
    public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
    public IO_COUNTERS IoInfo;
    public UIntPtr ProcessMemoryLimit;
    public UIntPtr JobMemoryLimit;
    public UIntPtr PeakProcessMemoryUsed;
    public UIntPtr PeakJobMemoryUsed;
}

// Tempos em unidades de 100 ns; continua valido apos o termino dos processos.
[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
{
    public long TotalUserTime;
    public long TotalKernelTime;
    public long ThisPeriodTotalUserTime;
    public long ThisPeriodTotalKernelTime;
    public uint TotalPageFaultCount;
    public uint TotalProcesses;
    public uint ActiveProcesses;
    public uint TotalTerminatedProcesses;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_BASIC_UI_RESTRICTIONS
{
    public uint UIRestrictionsClass;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_ASSOCIATE_COMPLETION_PORT
{
    public IntPtr CompletionKey;
    public IntPtr CompletionPort;
}

// Union da API Win32: CpuRate e Weight ocupam o mesmo offset.
[StructLayout(LayoutKind.Explicit)]
internal struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
{
    [FieldOffset(0)] public uint ControlFlags;
    [FieldOffset(4)] public uint CpuRate;
    [FieldOffset(4)] public uint Weight;
}

// Declaracoes P/Invoke para Job Objects e porta de conclusao (kernel32.dll).
internal static class NativeMethods
{
    private const string Kernel32 = "kernel32.dll";

    [DllImport(Kernel32, CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeJobHandle CreateJobObjectW(IntPtr atributos, string? nome);

    [DllImport(Kernel32, CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeJobHandle OpenJobObjectW(
        uint acessoDesejado,
        [MarshalAs(UnmanagedType.Bool)] bool herdarHandle,
        string nome);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AssignProcessToJobObject(SafeJobHandle trabalho, IntPtr processo);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetInformationJobObject(
        SafeJobHandle trabalho,
        ClasseInformacaoTrabalho classe,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION informacao,
        uint tamanho);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetInformationJobObject(
        SafeJobHandle trabalho,
        ClasseInformacaoTrabalho classe,
        ref JOBOBJECT_CPU_RATE_CONTROL_INFORMATION informacao,
        uint tamanho);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetInformationJobObject(
        SafeJobHandle trabalho,
        ClasseInformacaoTrabalho classe,
        ref JOBOBJECT_BASIC_UI_RESTRICTIONS informacao,
        uint tamanho);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetInformationJobObject(
        SafeJobHandle trabalho,
        ClasseInformacaoTrabalho classe,
        ref JOBOBJECT_ASSOCIATE_COMPLETION_PORT informacao,
        uint tamanho);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern IntPtr CreateIoCompletionPort(
        IntPtr arquivo, IntPtr portaExistente, IntPtr chave, uint threadsConcorrentes);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetQueuedCompletionStatus(
        IntPtr porta, out uint mensagem, out IntPtr chave, out IntPtr pid, uint milissegundos);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostQueuedCompletionStatus(IntPtr porta, uint mensagem, IntPtr chave, IntPtr pid);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern IntPtr OpenProcess(uint acesso, [MarshalAs(UnmanagedType.Bool)] bool herdar, int pid);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetExitCodeProcess(IntPtr processo, out uint codigoSaida);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryInformationJobObject(
        SafeJobHandle trabalho,
        ClasseInformacaoTrabalho classe,
        out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION informacao,
        uint tamanho,
        IntPtr tamanhoRetornado);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryInformationJobObject(
        SafeJobHandle trabalho,
        ClasseInformacaoTrabalho classe,
        out JOBOBJECT_EXTENDED_LIMIT_INFORMATION informacao,
        uint tamanho,
        IntPtr tamanhoRetornado);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool TerminateJobObject(SafeJobHandle trabalho, uint codigoSaida);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr handle);
}

internal sealed class SafeKernelHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private SafeKernelHandle() : base(true)
    {
    }

    public SafeKernelHandle(IntPtr handle) : base(true)
    {
        SetHandle(handle);
    }

    protected override bool ReleaseHandle()
    {
        return NativeMethods.CloseHandle(handle);
    }
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct STARTUPINFO
{
    public int cb;
    public IntPtr lpReserved;
    public IntPtr lpDesktop;
    public IntPtr lpTitle;
    public int dwX;
    public int dwY;
    public int dwXSize;
    public int dwYSize;
    public int dwXCountChars;
    public int dwYCountChars;
    public int dwFillAttribute;
    public int dwFlags;
    public short wShowWindow;
    public short cbReserved2;
    public IntPtr lpReserved2;
    public IntPtr hStdInput;
    public IntPtr hStdOutput;
    public IntPtr hStdError;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROCESS_INFORMATION
{
    public IntPtr hProcess;
    public IntPtr hThread;
    public int dwProcessId;
    public int dwThreadId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SECURITY_ATTRIBUTES
{
    public int nLength;
    public IntPtr lpSecurityDescriptor;
    public int bInheritHandle;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SID_AND_ATTRIBUTES
{
    public IntPtr Sid;
    public uint Attributes;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TOKEN_MANDATORY_LABEL
{
    public SID_AND_ATTRIBUTES Label;
}

// Declaracoes P/Invoke para criar processos suspensos, pipes e tokens Low.
internal static class NativeMetodosProcesso
{
    private const string Kernel32 = "kernel32.dll";
    private const string Advapi32 = "advapi32.dll";

    public const uint CreateSuspended = 0x00000004;
    public const uint CreateUnicodeEnvironment = 0x00000400;
    public const uint CreateNoWindow = 0x08000000;
    public const int StartfUseStdHandles = 0x00000100;
    public const uint Infinito = 0xFFFFFFFF;
    public const uint HandleFlagInherit = 0x00000001;

    public const uint TokenQuery = 0x0008;
    public const uint TokenDuplicate = 0x0002;
    public const uint TokenAssignPrimary = 0x0001;
    public const uint TokenAdjustDefault = 0x0080;
    public const uint MaximumAllowed = 0x02000000;
    public const int SecurityImpersonation = 2;
    public const int TokenPrimary = 1;
    public const int TokenIntegrityLevel = 25;
    public const uint SeGroupIntegrity = 0x00000020;

    public const int SeFileObject = 1;
    public const uint LabelSecurityInformation = 0x00000010;

    [DllImport(Kernel32, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreateProcessW(
        string? nomeAplicacao,
        System.Text.StringBuilder linhaComando,
        IntPtr atributosProcesso,
        IntPtr atributosThread,
        [MarshalAs(UnmanagedType.Bool)] bool herdarHandles,
        uint sinalizadores,
        IntPtr ambiente,
        string? diretorioAtual,
        ref STARTUPINFO inicio,
        out PROCESS_INFORMATION informacao);

    [DllImport(Advapi32, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreateProcessAsUserW(
        SafeKernelHandle token,
        string? nomeAplicacao,
        System.Text.StringBuilder linhaComando,
        IntPtr atributosProcesso,
        IntPtr atributosThread,
        [MarshalAs(UnmanagedType.Bool)] bool herdarHandles,
        uint sinalizadores,
        IntPtr ambiente,
        string? diretorioAtual,
        ref STARTUPINFO inicio,
        out PROCESS_INFORMATION informacao);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern uint ResumeThread(SafeKernelHandle thread);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool TerminateProcess(SafeKernelHandle processo, uint codigoSaida);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern uint WaitForSingleObject(SafeKernelHandle objeto, uint milissegundos);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetExitCodeProcess(SafeKernelHandle processo, out uint codigoSaida);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CreatePipe(
        out SafeFileHandle leitura, out SafeFileHandle escrita, ref SECURITY_ATTRIBUTES atributos, uint tamanho);

    [DllImport(Kernel32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetHandleInformation(SafeHandle handle, uint mascara, uint sinalizadores);

    [DllImport(Kernel32, CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFileW(
        string nome, uint acesso, uint compartilhamento, ref SECURITY_ATTRIBUTES atributos,
        uint disposicao, uint sinalizadores, IntPtr modelo);

    [DllImport(Kernel32)]
    internal static extern uint GetConsoleOutputCP();

    [DllImport(Kernel32)]
    internal static extern uint GetOEMCP();

    [DllImport(Kernel32)]
    internal static extern IntPtr GetCurrentProcess();

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern IntPtr LocalFree(IntPtr memoria);

    [DllImport(Advapi32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool OpenProcessToken(IntPtr processo, uint acesso, out SafeKernelHandle token);

    [DllImport(Advapi32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DuplicateTokenEx(
        SafeKernelHandle token, uint acesso, IntPtr atributos, int nivelPersonificacao, int tipo,
        out SafeKernelHandle novoToken);

    [DllImport(Advapi32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetTokenInformation(
        SafeKernelHandle token, int classe, ref TOKEN_MANDATORY_LABEL informacao, uint tamanho);

    [DllImport(Advapi32, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ConvertStringSidToSidW(string sid, out IntPtr resultado);

    [DllImport(Advapi32)]
    internal static extern uint GetLengthSid(IntPtr sid);

    [DllImport(Advapi32, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string descritor, uint revisao, out IntPtr resultado, IntPtr tamanho);

    [DllImport(Advapi32, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetSecurityDescriptorSacl(
        IntPtr descritor,
        [MarshalAs(UnmanagedType.Bool)] out bool presente,
        out IntPtr sacl,
        [MarshalAs(UnmanagedType.Bool)] out bool padrao);

    // Retorna o codigo de erro direto (nao usa GetLastError).
    [DllImport(Advapi32, CharSet = CharSet.Unicode)]
    internal static extern uint SetNamedSecurityInfoW(
        string objeto, int tipo, uint informacao, IntPtr dono, IntPtr grupo, IntPtr dacl, IntPtr sacl);
}
