namespace MiniDocker.Nucleo.Modelos;

public sealed record LimitesRecursos
{
    public long? MemoriaMaximaBytes { get; init; }
    public int? ProcessosMaximos { get; init; }
    public int? PercentualMaximoCpu { get; init; }

    public static LimitesRecursos Nenhum { get; } = new LimitesRecursos();

    public bool AlgumDefinido
    {
        get
        {
            return MemoriaMaximaBytes != null
                || ProcessosMaximos != null
                || PercentualMaximoCpu != null;
        }
    }

    public void Validar()
    {
        if (MemoriaMaximaBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MemoriaMaximaBytes),
                "O limite de memoria precisa ser maior que zero.");
        }

        if (ProcessosMaximos <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ProcessosMaximos),
                "O limite de processos precisa ser maior que zero.");
        }

        if (PercentualMaximoCpu < 1 || PercentualMaximoCpu > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(PercentualMaximoCpu),
                "O limite de CPU precisa estar entre 1 e 100 por cento.");
        }
    }
}

public sealed record ContabilidadeTrabalho(
    double TempoCpuMs,
    long PicoMemoriaBytes,
    int TotalProcessos,
    long FalhasDePagina,
    int ProcessosAtivos = 0);
