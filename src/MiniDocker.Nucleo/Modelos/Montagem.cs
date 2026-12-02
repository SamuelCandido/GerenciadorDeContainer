using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MiniDocker.Nucleo.Modelos;

public sealed record Montagem
{
    public required string Origem { get; init; }
    public required string Destino { get; init; }
    public string? NomeVolume { get; init; }
    public bool SomenteLeitura { get; init; }

    [JsonIgnore]
    public bool Nomeado
    {
        get { return NomeVolume != null; }
    }
}

public static class EspecificacaoVolume
{
    private static readonly Regex PadraoNome = new Regex(
        "^[A-Za-z0-9][A-Za-z0-9_.-]{0,62}$", RegexOptions.Compiled);

    // Separa ORIGEM:DESTINO[:ro|:rw] respeitando "C:\..." na origem.
    public static (string Origem, string Destino, bool SomenteLeitura) Separar(string especificacao)
    {
        var somenteLeitura = false;
        if (especificacao.EndsWith(":ro", StringComparison.OrdinalIgnoreCase)
            || especificacao.EndsWith(":rw", StringComparison.OrdinalIgnoreCase))
        {
            somenteLeitura = especificacao.EndsWith(":ro", StringComparison.OrdinalIgnoreCase);
            especificacao = especificacao.Substring(0, especificacao.Length - 3);
        }

        var inicio = especificacao.Length > 2 && char.IsLetter(especificacao[0]) && especificacao[1] == ':' ? 2 : 0;
        var separador = especificacao.IndexOf(':', inicio);

        if (separador <= 0 || separador == especificacao.Length - 1)
        {
            throw new ArgumentException(
                "Volume invalido: '" + especificacao + "'. Use -v PASTA_DO_HOST:DESTINO[:ro] ou -v NOME_DO_VOLUME:DESTINO.");
        }

        var origem = especificacao.Substring(0, separador);
        var destino = especificacao.Substring(separador + 1);

        if (destino.Contains(':'))
        {
            throw new ArgumentException(
                "Destino de volume invalido: '" + destino + "'. Use um caminho dentro do container, como 'dados'.");
        }

        return (origem, destino, somenteLeitura);
    }

    public static bool EhNomeado(string origem)
    {
        return !origem.Contains('/')
            && !origem.Contains('\\')
            && !origem.Contains(':')
            && !origem.StartsWith('.');
    }

    public static void ValidarNome(string nome)
    {
        if (!PadraoNome.IsMatch(nome))
        {
            throw new ArgumentException(
                "Nome de volume invalido: '" + nome + "'. Use letras, digitos, '_', '.' ou '-'.");
        }
    }
}
