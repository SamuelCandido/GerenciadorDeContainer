using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace MiniDocker.Nucleo.Modelos;

public class Conteiner
{
    public string Id { get; set; } = GerarId();
    public string Nome { get; set; } = string.Empty;
    public string Comando { get; set; } = string.Empty;
    public string Imagem { get; set; } = Modelos.Imagem.NomeScratch;
    public Dictionary<string, string> Ambiente { get; set; } = new Dictionary<string, string>();
    public EstadoConteiner Estado { get; set; } = EstadoConteiner.Criado;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime? IniciadoEm { get; set; }
    public DateTime? FinalizadoEm { get; set; }
    public string CaminhoRootFs { get; set; } = string.Empty;
    public int? IdProcesso { get; set; }
    public int? CodigoSaida { get; set; }
    public LimitesRecursos Limites { get; set; } = LimitesRecursos.Nenhum;
    public bool RemoverAoFinalizar { get; set; }
    public List<Montagem> Volumes { get; set; } = new List<Montagem>();
    public bool Privilegiado { get; set; }
    public PoliticaReinicio Reinicio { get; set; } = PoliticaReinicio.Nunca;
    public int Reinicios { get; set; }
    public string? Grupo { get; set; }
    public string? Projeto { get; set; }
    public List<MapeamentoPorta> Portas { get; set; } = new List<MapeamentoPorta>();
    public string? MotivoTermino { get; set; }

    // Marcado antes do TerminateJobObject para o dono saber que foi stop.
    public bool ParadaSolicitada { get; set; }

    public long? MemoriaUsadaBytes { get; set; }
    public double? TempoCpuMs { get; set; }
    public int? TotalProcessos { get; set; }
    public long? FalhasDePagina { get; set; }

    [JsonIgnore]
    public string NomeTrabalho
    {
        get { return @"Local\MiniDocker-" + Id; }
    }

    private static string GerarId()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
    }
}
