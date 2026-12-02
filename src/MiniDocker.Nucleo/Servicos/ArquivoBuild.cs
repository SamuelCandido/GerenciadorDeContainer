namespace MiniDocker.Nucleo.Servicos;

public sealed record InstrucaoBuild(string Nome, string Argumentos, int Linha)
{
    public override string ToString()
    {
        return Nome + " " + Argumentos;
    }
}

public static class ArquivoBuild
{
    public const string NomePadrao = "MiniDockerfile";

    private static readonly string[] InstrucoesConhecidas = { "FROM", "COPY", "RUN", "ENV", "CMD" };

    public static IReadOnlyList<InstrucaoBuild> Ler(string caminho)
    {
        return Interpretar(File.ReadAllLines(caminho));
    }

    public static IReadOnlyList<InstrucaoBuild> Interpretar(IEnumerable<string> linhas)
    {
        var instrucoes = new List<InstrucaoBuild>();
        var numero = 0;

        foreach (var bruta in linhas)
        {
            numero++;
            var linha = bruta.Trim();
            if (linha.Length == 0 || linha.StartsWith('#'))
            {
                continue;
            }

            var espaco = linha.IndexOfAny(new[] { ' ', '\t' });
            var nome = (espaco < 0 ? linha : linha.Substring(0, espaco)).ToUpperInvariant();
            var argumentos = espaco < 0 ? string.Empty : linha.Substring(espaco + 1).Trim();

            if (!InstrucoesConhecidas.Contains(nome))
            {
                throw new FormatException("Linha " + numero + ": instrucao desconhecida '" + nome + "'.");
            }

            if (argumentos.Length == 0)
            {
                throw new FormatException("Linha " + numero + ": " + nome + " precisa de argumentos.");
            }

            instrucoes.Add(new InstrucaoBuild(nome, argumentos, numero));
        }

        if (instrucoes.Count == 0 || instrucoes[0].Nome != "FROM")
        {
            throw new FormatException("O MiniDockerfile precisa comecar com FROM.");
        }

        if (instrucoes.Skip(1).Any(i => i.Nome == "FROM"))
        {
            throw new FormatException("Apenas um FROM e suportado.");
        }

        return instrucoes;
    }

    // Build sem MiniDockerfile: FROM scratch + COPY . . + CMD automatico.
    public static IReadOnlyList<InstrucaoBuild> Implicito(string contexto, bool detectarComando)
    {
        var instrucoes = new List<InstrucaoBuild>
        {
            new InstrucaoBuild("FROM", "scratch", 0),
            new InstrucaoBuild("COPY", ". .", 0)
        };

        if (detectarComando)
        {
            var programa = DetectarComando(contexto);
            if (programa != null)
            {
                instrucoes.Add(new InstrucaoBuild("CMD", programa, 0));
            }
        }

        return instrucoes;
    }

    public static string? DetectarComando(string contexto)
    {
        string[] extensoes = { ".bat", ".cmd", ".exe" };
        var programas = new List<string>();

        foreach (var arquivo in Directory.EnumerateFiles(contexto))
        {
            var ext = Path.GetExtension(arquivo).ToLowerInvariant();
            if (extensoes.Contains(ext))
            {
                var nome = Path.GetFileName(arquivo);
                if (nome != null)
                {
                    programas.Add(nome);
                }
            }
        }

        programas.Sort(StringComparer.OrdinalIgnoreCase);

        if (programas.Count == 0)
        {
            return null;
        }

        if (programas.Count == 1)
        {
            return programas[0];
        }

        throw new InvalidOperationException(
            "A pasta tem mais de um programa (" + string.Join(", ", programas) + "). " +
            "Diga qual deve rodar com --cmd. Ex.: minidocker build -t app --cmd " + programas[0] + " PASTA");
    }

    public static (string Chave, string Valor) SepararEnv(string argumentos)
    {
        var igual = argumentos.IndexOf('=');
        var espaco = argumentos.IndexOfAny(new[] { ' ', '\t' });
        var separador = igual >= 0 && (espaco < 0 || igual < espaco) ? igual : espaco;

        if (separador <= 0)
        {
            throw new FormatException("ENV invalido: '" + argumentos + "'. Use CHAVE=valor.");
        }

        var chave = argumentos.Substring(0, separador).Trim();
        var valor = argumentos.Substring(separador + 1).Trim();
        return (chave, valor);
    }

    public static (string Origem, string Destino) SepararCopy(string argumentos)
    {
        var partes = argumentos.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length != 2)
        {
            throw new FormatException("COPY invalido: '" + argumentos + "'. Use COPY origem destino.");
        }

        return (partes[0], partes[1]);
    }
}
