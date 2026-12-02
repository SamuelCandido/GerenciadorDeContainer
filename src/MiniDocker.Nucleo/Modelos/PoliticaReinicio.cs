using System.Text.Json.Serialization;

namespace MiniDocker.Nucleo.Modelos;

[JsonConverter(typeof(JsonStringEnumConverter<ModoReinicio>))]
public enum ModoReinicio
{
    Nao,
    EmFalha,
    Sempre
}

public sealed record PoliticaReinicio
{
    public ModoReinicio Modo { get; init; } = ModoReinicio.Nao;
    public int? MaximoTentativas { get; init; }

    public static PoliticaReinicio Nunca { get; } = new PoliticaReinicio();

    public bool DeveReiniciar(int codigoSaida, int reiniciosFeitos)
    {
        if (Modo == ModoReinicio.Sempre)
        {
            return true;
        }

        if (Modo == ModoReinicio.EmFalha)
        {
            if (codigoSaida == 0)
            {
                return false;
            }

            return !MaximoTentativas.HasValue || reiniciosFeitos < MaximoTentativas.Value;
        }

        return false;
    }

    // Backoff exponencial: 1s, 2s, 4s... ate 30s.
    public static TimeSpan Espera(int reiniciosFeitos)
    {
        var segundos = Math.Min(30, Math.Pow(2, Math.Min(reiniciosFeitos, 5)));
        return TimeSpan.FromSeconds(segundos);
    }

    public static PoliticaReinicio Interpretar(string texto)
    {
        var partes = texto.Split(':', 2);
        var modo = partes[0].ToLowerInvariant();

        if (modo == "no" && partes.Length == 1)
        {
            return Nunca;
        }

        if (modo == "always" && partes.Length == 1)
        {
            return new PoliticaReinicio { Modo = ModoReinicio.Sempre };
        }

        if (modo == "on-failure")
        {
            int? maximo = null;
            if (partes.Length == 2)
            {
                if (!int.TryParse(partes[1], out var n) || n <= 0)
                {
                    throw new ArgumentException("--restart invalido: '" + texto + "'. Ex.: on-failure:3");
                }

                maximo = n;
            }

            return new PoliticaReinicio
            {
                Modo = ModoReinicio.EmFalha,
                MaximoTentativas = maximo
            };
        }

        throw new ArgumentException("--restart invalido: '" + texto + "'. Use no, on-failure[:N] ou always.");
    }

    public override string ToString()
    {
        if (Modo == ModoReinicio.Sempre)
        {
            return "always";
        }

        if (Modo == ModoReinicio.EmFalha)
        {
            return MaximoTentativas.HasValue ? "on-failure:" + MaximoTentativas.Value : "on-failure";
        }

        return "no";
    }
}
