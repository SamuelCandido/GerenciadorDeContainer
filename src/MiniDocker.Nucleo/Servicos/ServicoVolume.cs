using MiniDocker.Nucleo.Modelos;
using MiniDocker.Nucleo.Repositorios;

namespace MiniDocker.Nucleo.Servicos;

public sealed record InfoVolume(string Nome, string Caminho, long TamanhoBytes, IReadOnlyList<string> Conteineres);

public class ServicoVolume
{
    private readonly string raizVolumes;
    private readonly IRepositorioConteiner conteineres;

    public ServicoVolume(string? raizWorkspace = null, IRepositorioConteiner? conteineres = null)
    {
        raizVolumes = Path.Combine(Workspace.Raiz(raizWorkspace), "volumes");
        this.conteineres = conteineres ?? new RepositorioConteinerArquivo(raizWorkspace);
        Directory.CreateDirectory(raizVolumes);
    }

    public string Criar(string nome)
    {
        EspecificacaoVolume.ValidarNome(nome);
        var caminho = Caminho(nome);
        Directory.CreateDirectory(caminho);
        return caminho;
    }

    public IReadOnlyList<InfoVolume> Listar()
    {
        var todos = conteineres.ObterTodos();
        var nomes = new List<string>();
        foreach (var pasta in Directory.EnumerateDirectories(raizVolumes))
        {
            var nome = Path.GetFileName(pasta);
            if (nome != null)
            {
                nomes.Add(nome);
            }
        }

        nomes.Sort(StringComparer.Ordinal);

        var resultado = new List<InfoVolume>();
        foreach (var nome in nomes)
        {
            resultado.Add(Informacoes(nome, todos));
        }

        return resultado;
    }

    public InfoVolume Obter(string nome)
    {
        EspecificacaoVolume.ValidarNome(nome);
        if (!Directory.Exists(Caminho(nome)))
        {
            throw new InvalidOperationException("Volume '" + nome + "' nao existe.");
        }

        return Informacoes(nome, conteineres.ObterTodos());
    }

    public void Remover(string nome)
    {
        var volume = Obter(nome);
        if (volume.Conteineres.Count > 0)
        {
            throw new InvalidOperationException(
                "O volume '" + nome + "' esta em uso por: " + string.Join(", ", volume.Conteineres) + ". Remova os containers antes.");
        }

        Workspace.ApagarDiretorio(volume.Caminho);
    }

    private string Caminho(string nome)
    {
        return Path.Combine(raizVolumes, nome);
    }

    private InfoVolume Informacoes(string nome, IReadOnlyList<Conteiner> todos)
    {
        var caminho = Caminho(nome);
        var usando = new List<string>();

        foreach (var c in todos)
        {
            foreach (var v in c.Volumes)
            {
                if (v.NomeVolume == nome)
                {
                    usando.Add(c.Nome);
                    break;
                }
            }
        }

        return new InfoVolume(nome, caminho, Workspace.TamanhoDiretorio(caminho), usando);
    }
}
