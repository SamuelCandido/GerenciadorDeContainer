using System.Diagnostics;

namespace MiniDocker.Nucleo;

internal static class Workspace
{
    // Pula pontos de reanalise para que commit e rm nao entrem nos volumes montados.
    private static readonly EnumerationOptions SemSeguirLinks = new EnumerationOptions
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    public static string Raiz(string? raiz)
    {
        if (raiz != null)
        {
            return raiz;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".minidocker");
    }

    public static void CopiarDiretorio(string origem, string destino)
    {
        Directory.CreateDirectory(destino);

        foreach (var diretorio in Directory.EnumerateDirectories(origem, "*", SemSeguirLinks))
        {
            var subpasta = Path.Combine(destino, Path.GetRelativePath(origem, diretorio));
            Directory.CreateDirectory(subpasta);
        }

        foreach (var arquivo in Directory.EnumerateFiles(origem, "*", SemSeguirLinks))
        {
            var destinoArquivo = Path.Combine(destino, Path.GetRelativePath(origem, arquivo));
            File.Copy(arquivo, destinoArquivo, true);
        }
    }

    public static long TamanhoDiretorio(string diretorio)
    {
        if (!Directory.Exists(diretorio))
        {
            return 0;
        }

        long total = 0;
        foreach (var arquivo in Directory.EnumerateFiles(diretorio, "*", SemSeguirLinks))
        {
            total += new FileInfo(arquivo).Length;
        }

        return total;
    }

    public static bool DiretorioVazio(string diretorio)
    {
        if (!Directory.Exists(diretorio))
        {
            return true;
        }

        return !Directory.EnumerateFileSystemEntries(diretorio).Any();
    }

    // Remove junctions sem apagar o conteudo da pasta de destino no host.
    public static void ApagarDiretorio(string diretorio)
    {
        if (!Directory.Exists(diretorio))
        {
            return;
        }

        if (EhLink(diretorio))
        {
            RemoverLink(diretorio);
            return;
        }

        foreach (var entrada in Directory.EnumerateFileSystemEntries(diretorio))
        {
            if (Directory.Exists(entrada))
            {
                ApagarDiretorio(entrada);
            }
            else
            {
                File.Delete(entrada);
            }
        }

        Directory.Delete(diretorio);
    }

    public static bool EhLink(string caminho)
    {
        if (!File.Exists(caminho) && !Directory.Exists(caminho))
        {
            return false;
        }

        return File.GetAttributes(caminho).HasFlag(FileAttributes.ReparsePoint);
    }

    // Usa mklink /J (junction NTFS), que funciona sem privilegio de administrador.
    public static void CriarJuncao(string link, string alvo)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, alvo);
            return;
        }

        var raizWin = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        var informacoes = new ProcessStartInfo
        {
            FileName = Path.Combine(raizWin, "System32", "cmd.exe"),
            Arguments = "/s /c \"mklink /J \"" + link + "\" \"" + alvo + "\"\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using (var processo = Process.Start(informacoes)!)
        {
            var erro = processo.StandardError.ReadToEnd();
            processo.StandardOutput.ReadToEnd();
            processo.WaitForExit();

            if (processo.ExitCode != 0)
            {
                throw new IOException("Nao foi possivel montar '" + alvo + "' em '" + link + "': " + erro.Trim());
            }
        }
    }

    public static void RemoverLink(string link)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.Delete(link, false);
        }
        else
        {
            File.Delete(link);
        }
    }

    public static string CaminhoDentro(string raiz, string relativo)
    {
        var raizCompleta = Path.GetFullPath(raiz);
        var limpo = relativo.TrimStart('/', '\\');
        var caminho = Path.GetFullPath(Path.Combine(raizCompleta, limpo));
        var relativoFinal = Path.GetRelativePath(raizCompleta, caminho);

        if (relativoFinal == ".."
            || relativoFinal.StartsWith(".." + Path.DirectorySeparatorChar)
            || Path.IsPathRooted(relativoFinal))
        {
            throw new InvalidOperationException("O caminho '" + relativo + "' sai de '" + raiz + "'.");
        }

        return caminho;
    }
}
