using System.Globalization;

namespace MiniDocker.Nucleo.Modelos;

public sealed record LinhaLog(string Conteiner, DateTime? Momento, string Texto)
{
    public static string Formatar(DateTime momento, string texto)
    {
        return momento.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) + " " + texto;
    }

    public static LinhaLog Interpretar(string conteiner, string linha)
    {
        var espaco = linha.IndexOf(' ');
        if (espaco >= 20 && linha.Substring(0, espaco).Contains('T'))
        {
            var trechoData = linha.Substring(0, espaco);
            if (DateTime.TryParse(trechoData, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var momento))
            {
                return new LinhaLog(conteiner, momento, linha.Substring(espaco + 1));
            }
        }

        return new LinhaLog(conteiner, null, linha);
    }
}
