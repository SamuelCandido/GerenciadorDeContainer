using System.Text;
using System.Text.Json;

namespace MiniDocker.Nucleo.Servicos;

public sealed record Evento(DateTime Momento, string Conteiner, string Tipo, string? Detalhe = null)
{
    public bool EhErro
    {
        get { return Tipo == TiposEvento.Erro || Tipo == TiposEvento.Falhou; }
    }

    public override string ToString()
    {
        var linha = string.Format(
            "{0:yyyy-MM-dd HH:mm:ss}  {1,-16} {2,-10} {3}",
            Momento.ToLocalTime(), Conteiner, Tipo, Detalhe);
        return linha.TrimEnd();
    }
}

public static class TiposEvento
{
    public const string Criado = "criado";
    public const string Iniciado = "iniciado";
    public const string Terminou = "terminou";
    public const string Falhou = "falhou";
    public const string Reiniciando = "reiniciando";
    public const string Parado = "parado";
    public const string Removido = "removido";
    public const string Erro = "erro";
}

// Grava e le eventos em eventos.jsonl com trava entre processos.
public sealed class RegistroEventos
{
    private static readonly object Sincronizador = new object();
    private static readonly TimeSpan EsperaMaximaTrava = TimeSpan.FromSeconds(10);

    private readonly string caminho;

    public RegistroEventos(string? raizWorkspace = null)
    {
        var raiz = Workspace.Raiz(raizWorkspace);
        Directory.CreateDirectory(raiz);
        caminho = Path.Combine(raiz, "eventos.jsonl");
    }

    public void Registrar(string conteiner, string tipo, string? detalhe = null)
    {
        var linha = JsonSerializer.Serialize(new Evento(DateTime.UtcNow, conteiner, tipo, detalhe)) + "\n";

        lock (Sincronizador)
        {
            using (var trava = AbrirTrava())
            using (var fluxo = new FileStream(caminho, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            using (var escritor = new StreamWriter(fluxo))
            {
                escritor.Write(linha);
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
                return new FileStream(caminho + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < limite)
            {
                Thread.Sleep(10);
            }
        }
    }

    public long Ler(long posicao, Action<Evento> aoLer)
    {
        if (!File.Exists(caminho))
        {
            return posicao;
        }

        using (var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            fluxo.Seek(posicao, SeekOrigin.Begin);
            using (var leitor = new StreamReader(fluxo))
            {
                var consumido = posicao;
                var resto = leitor.ReadToEnd();
                var inicio = 0;

                while (true)
                {
                    var fim = resto.IndexOf('\n', inicio);
                    if (fim < 0)
                    {
                        break;
                    }

                    var trechoComQuebra = resto.Substring(inicio, fim - inicio + 1);
                    var texto = resto.Substring(inicio, fim - inicio).Trim();
                    consumido += Encoding.UTF8.GetByteCount(trechoComQuebra);
                    inicio = fim + 1;

                    if (texto.Length > 0)
                    {
                        var evento = TentarLer(texto);
                        if (evento != null)
                        {
                            aoLer(evento);
                        }
                    }
                }

                return consumido;
            }
        }
    }

    public IReadOnlyList<Evento> LerTodos()
    {
        var eventos = new List<Evento>();
        Ler(0, evento => eventos.Add(evento));
        return eventos;
    }

    private static Evento? TentarLer(string linha)
    {
        try
        {
            return JsonSerializer.Deserialize<Evento>(linha);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
