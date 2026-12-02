using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MiniDocker.Nucleo.Interop;

// Confinamento por nivel de integridade baixo (regra no-write-up do Windows).
internal static class IntegridadeBaixa
{
    private const string SidBaixa = "S-1-16-4096";
    private const string RotuloBaixo = "S:(ML;OICI;NW;;;LW)";
    private const string RotuloMedio = "S:(ML;OICI;NW;;;ME)";

    public static void ExigirWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Executar containers requer Windows. Neste sistema funcionam build sem RUN, create, images, volumes e scale.");
        }
    }

    // Duplica o token do usuario atual e rebaixa para integridade Low.
    public static SafeKernelHandle CriarToken()
    {
        ExigirWindows();
        if (!NativeMetodosProcesso.OpenProcessToken(
                NativeMetodosProcesso.GetCurrentProcess(),
                NativeMetodosProcesso.TokenDuplicate | NativeMetodosProcesso.TokenQuery |
                NativeMetodosProcesso.TokenAssignPrimary | NativeMetodosProcesso.TokenAdjustDefault,
                out var atual))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel abrir o token do processo.");
        }

        using (atual)
        {
            if (!NativeMetodosProcesso.DuplicateTokenEx(
                    atual, NativeMetodosProcesso.MaximumAllowed, IntPtr.Zero,
                    NativeMetodosProcesso.SecurityImpersonation, NativeMetodosProcesso.TokenPrimary,
                    out var novo))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel duplicar o token.");
            }

            try
            {
                RebaixarIntegridade(novo);
                return novo;
            }
            catch
            {
                novo.Dispose();
                throw;
            }
        }
    }

    // Rotula a pasta como Low (gravavel) ou Medium (somente leitura para processo Low).
    public static void RotularPasta(string pasta, bool somenteLeitura = false)
    {
        ExigirWindows();
        var sddl = somenteLeitura ? RotuloMedio : RotuloBaixo;
        if (!NativeMetodosProcesso.ConvertStringSecurityDescriptorToSecurityDescriptorW(
                sddl, 1, out var descritor, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Descritor de seguranca invalido.");
        }

        try
        {
            if (!NativeMetodosProcesso.GetSecurityDescriptorSacl(descritor, out _, out var sacl, out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Nao foi possivel ler o rotulo.");
            }

            var erro = NativeMetodosProcesso.SetNamedSecurityInfoW(
                pasta, NativeMetodosProcesso.SeFileObject, NativeMetodosProcesso.LabelSecurityInformation,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl);
            if (erro != 0)
            {
                throw new Win32Exception((int)erro,
                    "Nao foi possivel rotular '" + pasta + "' com integridade baixa. Use --privileged para rodar sem confinamento.");
            }
        }
        finally
        {
            NativeMetodosProcesso.LocalFree(descritor);
        }
    }

    private static void RebaixarIntegridade(SafeKernelHandle token)
    {
        if (!NativeMetodosProcesso.ConvertStringSidToSidW(SidBaixa, out var sid))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SID de integridade invalido.");
        }

        try
        {
            var rotulo = new TOKEN_MANDATORY_LABEL
            {
                Label = new SID_AND_ATTRIBUTES
                {
                    Sid = sid,
                    Attributes = NativeMetodosProcesso.SeGroupIntegrity
                }
            };
            var tamanho = (uint)Marshal.SizeOf<TOKEN_MANDATORY_LABEL>() + NativeMetodosProcesso.GetLengthSid(sid);

            if (!NativeMetodosProcesso.SetTokenInformation(
                    token, NativeMetodosProcesso.TokenIntegrityLevel, ref rotulo, tamanho))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Nao foi possivel rebaixar a integridade do token.");
            }
        }
        finally
        {
            NativeMetodosProcesso.LocalFree(sid);
        }
    }
}
