namespace MiniDocker.Nucleo.Modelos;

public sealed record OpcoesConteiner
{
    public LimitesRecursos Limites { get; init; } = LimitesRecursos.Nenhum;
    public IReadOnlyDictionary<string, string> Ambiente { get; init; } = new Dictionary<string, string>();
    public bool RemoverAoFinalizar { get; init; }
    public IReadOnlyList<string> Volumes { get; init; } = Array.Empty<string>();
    public bool Privilegiado { get; init; }
    public PoliticaReinicio Reinicio { get; init; } = PoliticaReinicio.Nunca;
    public string? Grupo { get; init; }
    public string? Projeto { get; init; }
    public IReadOnlyList<string> Portas { get; init; } = Array.Empty<string>();

    public static OpcoesConteiner Padrao { get; } = new OpcoesConteiner();
}
