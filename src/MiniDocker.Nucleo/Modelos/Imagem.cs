using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MiniDocker.Nucleo.Modelos;

public class Imagem
{
    public const string NomeScratch = "scratch";

    public string Id { get; set; } = GerarId();
    public string Repositorio { get; set; } = string.Empty;
    public string Tag { get; set; } = "latest";
    public DateTime CriadaEm { get; set; } = DateTime.UtcNow;
    public string? Comando { get; set; }
    public Dictionary<string, string> Ambiente { get; set; } = new Dictionary<string, string>();
    public List<string> Historico { get; set; } = new List<string>();
    public string CaminhoRootFs { get; set; } = string.Empty;
    public long TamanhoBytes { get; set; }

    [JsonIgnore]
    public string Referencia
    {
        get { return Repositorio + ":" + Tag; }
    }

    [JsonIgnore]
    public bool EhScratch
    {
        get { return Repositorio == NomeScratch; }
    }

    public static Imagem Scratch { get; } = new Imagem { Id = "", Repositorio = NomeScratch };

    private static string GerarId()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
    }
}

public static class ReferenciaImagem
{
    private static readonly Regex PadraoRepositorio = new Regex("^[a-z0-9][a-z0-9_.-]*$", RegexOptions.Compiled);
    private static readonly Regex PadraoTag = new Regex("^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$", RegexOptions.Compiled);

    public static (string Repositorio, string Tag) Separar(string referencia)
    {
        var separador = referencia.LastIndexOf(':');
        string repositorio;
        string tag;
        if (separador < 0)
        {
            repositorio = referencia;
            tag = "latest";
        }
        else
        {
            repositorio = referencia.Substring(0, separador);
            tag = referencia.Substring(separador + 1);
        }

        if (!PadraoRepositorio.IsMatch(repositorio))
        {
            throw new ArgumentException(
                "Nome de imagem invalido: '" + repositorio + "'. Use letras minusculas, digitos, '.', '_' ou '-'.");
        }

        if (!PadraoTag.IsMatch(tag))
        {
            throw new ArgumentException("Tag invalida: '" + tag + "'.");
        }

        return (repositorio, tag);
    }

    public static string Normalizar(string referencia)
    {
        var separada = Separar(referencia);
        return separada.Repositorio + ":" + separada.Tag;
    }
}
