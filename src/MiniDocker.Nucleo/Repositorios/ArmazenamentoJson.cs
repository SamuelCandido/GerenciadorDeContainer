using System.Text.Json;

namespace MiniDocker.Nucleo.Repositorios;

// Lista JSON com trava entre processos usando arquivo aberto com FileShare.None.
internal sealed class ArmazenamentoJson<T>
{
    private static readonly TimeSpan EsperaMaximaTrava = TimeSpan.FromSeconds(10);

    private readonly string caminhoArquivo;
    private readonly string caminhoTrava;
    private readonly object sincronizador = new object();
    private readonly JsonSerializerOptions opcoesJson = new JsonSerializerOptions { WriteIndented = true };

    public ArmazenamentoJson(string caminhoArquivo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminhoArquivo)!);
        this.caminhoArquivo = caminhoArquivo;
        caminhoTrava = caminhoArquivo + ".lock";
    }

    public List<T> Ler()
    {
        return ComTrava(Carregar);
    }

    public TResultado Alterar<TResultado>(Func<List<T>, TResultado> alteracao)
    {
        return ComTrava(() =>
        {
            var itens = Carregar();
            var resultado = alteracao(itens);
            Gravar(itens);
            return resultado;
        });
    }

    private TResultado ComTrava<TResultado>(Func<TResultado> acao)
    {
        lock (sincronizador)
        {
            using (var trava = AbrirTrava())
            {
                return acao();
            }
        }
    }

    private FileStream AbrirTrava()
    {
        var limite = DateTime.UtcNow + EsperaMaximaTrava;
        while (true)
        {
            try
            {
                return new FileStream(caminhoTrava, FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < limite)
            {
                Thread.Sleep(15);
            }
        }
    }

    private List<T> Carregar()
    {
        if (!File.Exists(caminhoArquivo))
        {
            return new List<T>();
        }

        var conteudo = File.ReadAllText(caminhoArquivo);
        if (string.IsNullOrWhiteSpace(conteudo))
        {
            return new List<T>();
        }

        return JsonSerializer.Deserialize<List<T>>(conteudo, opcoesJson) ?? new List<T>();
    }

    private void Gravar(List<T> itens)
    {
        var temporario = caminhoArquivo + ".tmp";
        File.WriteAllText(temporario, JsonSerializer.Serialize(itens, opcoesJson));
        File.Move(temporario, caminhoArquivo, true);
    }
}
