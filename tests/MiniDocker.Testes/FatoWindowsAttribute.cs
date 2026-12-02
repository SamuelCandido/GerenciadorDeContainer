namespace MiniDocker.Testes;

// Ignora testes dependentes de cmd.exe e Job Object quando rodar fora do Windows.
public sealed class FatoWindowsAttribute : FactAttribute
{
    public FatoWindowsAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Requer Windows: o container roda via cmd.exe dentro de um Job Object.";
        }
    }
}
