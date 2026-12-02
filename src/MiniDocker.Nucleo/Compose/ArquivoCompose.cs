using System.Text.RegularExpressions;
using MiniDocker.Nucleo.Modelos;
using MiniDocker.Nucleo.Servicos;

namespace MiniDocker.Nucleo.Compose;

public sealed record DefinicaoServico
{
    public required string Nome { get; init; }
    public required string Imagem { get; init; }
    public string? Build { get; init; }
    public string? Comando { get; init; }
    public int Replicas { get; init; } = 1;
    public IReadOnlyList<string> Volumes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Portas { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, string> Ambiente { get; init; } = new Dictionary<string, string>();
    public LimitesRecursos Limites { get; init; } = LimitesRecursos.Nenhum;
    public PoliticaReinicio Reinicio { get; init; } = PoliticaReinicio.Nunca;
    public bool Privilegiado { get; init; }
    public IReadOnlyList<string> DependeDe { get; init; } = Array.Empty<string>();
}

public sealed record DefinicaoCompose(string Projeto, string Diretorio, IReadOnlyList<DefinicaoServico> Servicos);

// Leitor de minicompose.ini com ordenacao topologica das dependencias.
public static class ArquivoCompose
{
    public const string NomePadrao = "minicompose.ini";

    private static readonly Regex PadraoNome = new Regex("^[a-z0-9][a-z0-9_-]{0,40}$", RegexOptions.Compiled);

    public static DefinicaoCompose Ler(string caminho)
    {
        var completo = Path.GetFullPath(caminho);
        if (!File.Exists(completo))
        {
            throw new FileNotFoundException(
                "Arquivo '" + caminho + "' nao encontrado. Crie um " + NomePadrao + " ou informe com --file.");
        }

        var diretorio = Path.GetDirectoryName(completo)!;
        return Interpretar(File.ReadAllLines(completo), diretorio);
    }

    public static DefinicaoCompose Interpretar(IEnumerable<string> linhas, string diretorio)
    {
        string? projeto = null;
        var secoes = new List<(string Nome, int Linha, List<(string Chave, string Valor, int Linha)> Opcoes)>();
        var numero = 0;

        foreach (var bruta in linhas)
        {
            numero++;
            var linha = bruta.Trim();
            if (linha.Length == 0 || linha[0] == '#' || linha[0] == ';')
            {
                continue;
            }

            if (linha.StartsWith('['))
            {
                if (!linha.EndsWith(']'))
                {
                    throw Erro(numero, "secao mal fechada: '" + linha + "'.");
                }

                var nome = linha.Substring(1, linha.Length - 2).Trim();
                if (!PadraoNome.IsMatch(nome))
                {
                    throw Erro(numero, "nome de servico invalido: '" + nome + "'. Use letras minusculas, digitos, '_' ou '-'.");
                }

                if (secoes.Any(s => s.Nome == nome))
                {
                    throw Erro(numero, "o servico '" + nome + "' aparece duas vezes.");
                }

                secoes.Add((nome, numero, new List<(string Chave, string Valor, int Linha)>()));
                continue;
            }

            var igual = linha.IndexOf('=');
            if (igual <= 0)
            {
                throw Erro(numero, "esperado 'chave = valor', encontrado '" + linha + "'.");
            }

            var chave = linha.Substring(0, igual).Trim().ToLowerInvariant();
            var valor = linha.Substring(igual + 1).Trim();

            if (secoes.Count == 0)
            {
                if (chave != "projeto")
                {
                    throw Erro(numero, "'" + chave + "' fora de um servico. Antes do primeiro [servico] so vale 'projeto'.");
                }

                projeto = NomeValido(valor);
                continue;
            }

            secoes[secoes.Count - 1].Opcoes.Add((chave, valor, numero));
        }

        if (secoes.Count == 0)
        {
            throw new FormatException("O compose nao define nenhum servico. Use [nome] para comecar um.");
        }

        if (projeto == null)
        {
            projeto = NomeDaPasta(diretorio);
        }

        var servicos = new List<DefinicaoServico>();
        foreach (var s in secoes)
        {
            servicos.Add(MontarServico(s.Nome, s.Linha, s.Opcoes, diretorio));
        }

        return new DefinicaoCompose(projeto, diretorio, OrdenarPorDependencia(servicos));
    }

    private static DefinicaoServico MontarServico(
        string nome, int linhaSecao, List<(string Chave, string Valor, int Linha)> opcoes, string diretorio)
    {
        string? imagem = null;
        string? build = null;
        string? comando = null;
        var replicas = 1;
        var volumes = new List<string>();
        var portas = new List<string>();
        var ambiente = new Dictionary<string, string>();
        var limites = LimitesRecursos.Nenhum;
        var reinicio = PoliticaReinicio.Nunca;
        var privilegiado = false;
        var depende = new List<string>();

        foreach (var item in opcoes)
        {
            try
            {
                switch (item.Chave)
                {
                    case "imagem":
                        imagem = item.Valor;
                        break;
                    case "build":
                        build = Path.GetFullPath(Path.Combine(diretorio, item.Valor));
                        break;
                    case "comando":
                        comando = item.Valor;
                        break;
                    case "replicas":
                        if (!int.TryParse(item.Valor, out var n) || n < 1)
                        {
                            throw new ArgumentException("replicas precisa ser um numero maior que zero, nao '" + item.Valor + "'.");
                        }

                        replicas = n;
                        break;
                    case "volume":
                        volumes.Add(ResolverVolume(item.Valor, diretorio));
                        break;
                    case "porta":
                        MapeamentoPorta.Interpretar(item.Valor);
                        portas.Add(item.Valor);
                        break;
                    case "env":
                        var igual = item.Valor.IndexOf('=');
                        if (igual <= 0)
                        {
                            throw new ArgumentException("env precisa ser CHAVE=valor, nao '" + item.Valor + "'.");
                        }

                        ambiente[item.Valor.Substring(0, igual).Trim()] = item.Valor.Substring(igual + 1).Trim();
                        break;
                    case "memoria":
                        limites = limites with { MemoriaMaximaBytes = Unidades.LerBytes(item.Valor) };
                        break;
                    case "cpus":
                        limites = limites with { PercentualMaximoCpu = Unidades.LerPercentualCpu(item.Valor) };
                        break;
                    case "pids":
                        limites = limites with { ProcessosMaximos = Unidades.LerInteiro(item.Valor, "pids") };
                        break;
                    case "restart":
                        reinicio = PoliticaReinicio.Interpretar(item.Valor);
                        break;
                    case "privilegiado":
                        privilegiado = LerSimNao(item.Valor);
                        break;
                    case "depende":
                        var listaDep = item.Valor.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        depende.AddRange(listaDep);
                        break;
                    default:
                        throw new ArgumentException(
                            "opcao desconhecida '" + item.Chave + "'. Validas: imagem, build, comando, replicas, volume, porta, env, memoria, cpus, pids, restart, privilegiado, depende.");
                }
            }
            catch (Exception excecao) when (excecao is ArgumentException || excecao is FormatException)
            {
                throw Erro(item.Linha, "[" + nome + "] " + excecao.Message);
            }
        }

        if (imagem == null && build == null)
        {
            throw Erro(linhaSecao, "[" + nome + "] precisa de 'imagem' ou 'build'.");
        }

        try
        {
            var mapeamentos = new List<MapeamentoPorta>();
            foreach (var p in portas)
            {
                mapeamentos.Add(MapeamentoPorta.Interpretar(p));
            }

            ServicoConteiner.ValidarPortasDoGrupo(mapeamentos, replicas);
        }
        catch (ArgumentException excecao)
        {
            throw Erro(linhaSecao, "[" + nome + "] " + excecao.Message);
        }

        return new DefinicaoServico
        {
            Nome = nome,
            Imagem = imagem ?? nome,
            Build = build,
            Comando = comando,
            Replicas = replicas,
            Volumes = volumes,
            Portas = portas,
            Ambiente = ambiente,
            Limites = limites,
            Reinicio = reinicio,
            Privilegiado = privilegiado,
            DependeDe = depende
        };
    }

    private static List<DefinicaoServico> OrdenarPorDependencia(List<DefinicaoServico> servicos)
    {
        var porNome = new Dictionary<string, DefinicaoServico>();
        foreach (var servico in servicos)
        {
            porNome[servico.Nome] = servico;
        }

        foreach (var servico in servicos)
        {
            foreach (var dep in servico.DependeDe)
            {
                if (!porNome.ContainsKey(dep))
                {
                    throw new FormatException("[" + servico.Nome + "] depende de '" + dep + "', que nao existe no arquivo.");
                }
            }
        }

        var ordem = new List<DefinicaoServico>();
        var visitando = new HashSet<string>();
        var feitos = new HashSet<string>();

        foreach (var servico in servicos)
        {
            Visitar(servico, porNome, visitando, feitos, ordem);
        }

        return ordem;
    }

    private static void Visitar(
        DefinicaoServico servico,
        Dictionary<string, DefinicaoServico> porNome,
        HashSet<string> visitando,
        HashSet<string> feitos,
        List<DefinicaoServico> ordem)
    {
        if (feitos.Contains(servico.Nome))
        {
            return;
        }

        if (!visitando.Add(servico.Nome))
        {
            throw new FormatException("Dependencia circular envolvendo '" + servico.Nome + "'.");
        }

        foreach (var dependencia in servico.DependeDe)
        {
            Visitar(porNome[dependencia], porNome, visitando, feitos, ordem);
        }

        visitando.Remove(servico.Nome);
        feitos.Add(servico.Nome);
        ordem.Add(servico);
    }

    private static string ResolverVolume(string valor, string diretorio)
    {
        var esp = EspecificacaoVolume.Separar(valor);
        var origem = esp.Origem;
        if (!EspecificacaoVolume.EhNomeado(origem) && !Path.IsPathRooted(origem))
        {
            origem = Path.GetFullPath(Path.Combine(diretorio, origem));
        }

        return origem + ":" + esp.Destino + (esp.SomenteLeitura ? ":ro" : "");
    }

    private static bool LerSimNao(string valor)
    {
        switch (valor.ToLowerInvariant())
        {
            case "sim":
            case "s":
            case "true":
            case "yes":
            case "1":
                return true;
            case "nao":
            case "não":
            case "n":
            case "false":
            case "no":
            case "0":
                return false;
            default:
                throw new ArgumentException("use sim ou nao, nao '" + valor + "'.");
        }
    }

    private static string NomeDaPasta(string diretorio)
    {
        var pasta = Path.GetFileName(Path.TrimEndingDirectorySeparator(diretorio)).ToLowerInvariant();
        var nome = Regex.Replace(pasta, "[^a-z0-9_-]", "-").Trim('-');
        if (nome.Length == 0)
        {
            return "projeto";
        }

        return nome.Length > 40 ? nome.Substring(0, 40) : nome;
    }

    private static string NomeValido(string nome)
    {
        if (PadraoNome.IsMatch(nome))
        {
            return nome;
        }

        throw new FormatException("Nome de projeto invalido: '" + nome + "'. Defina 'projeto = nome' no inicio do arquivo.");
    }

    private static FormatException Erro(int linha, string mensagem)
    {
        return new FormatException("Linha " + linha + ": " + mensagem);
    }
}
