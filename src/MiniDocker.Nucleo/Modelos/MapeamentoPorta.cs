using System.Net;
using System.Text.Json.Serialization;

namespace MiniDocker.Nucleo.Modelos;

public sealed record MapeamentoPorta
{
    public string Ip { get; init; } = IPAddress.Loopback.ToString();
    public int PortaHost { get; init; }
    public int PortaContainer { get; init; }
    public int? PortaHostAtual { get; init; }
    public int? PortaInterna { get; init; }

    [JsonIgnore]
    public bool Aleatoria
    {
        get { return PortaHost == 0; }
    }

    public string Descrever()
    {
        var porta = PortaHostAtual ?? PortaHost;
        var textoPorta = porta == 0 ? "?" : porta.ToString();
        return Ip + ":" + textoPorta + "->" + PortaContainer;
    }

    public static MapeamentoPorta Interpretar(string especificacao)
    {
        var texto = especificacao.Trim();
        if (texto.EndsWith("/udp", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Porta '" + especificacao + "': so TCP e suportado.");
        }

        if (texto.EndsWith("/tcp", StringComparison.OrdinalIgnoreCase))
        {
            texto = texto.Substring(0, texto.Length - 4);
        }

        var partes = texto.Split(':');
        string ip;
        string host;
        string container;

        if (partes.Length == 1)
        {
            ip = IPAddress.Loopback.ToString();
            host = "0";
            container = partes[0];
        }
        else if (partes.Length == 2)
        {
            ip = IPAddress.Loopback.ToString();
            host = partes[0];
            container = partes[1];
        }
        else if (partes.Length == 3)
        {
            ip = partes[0];
            host = partes[1];
            container = partes[2];
        }
        else
        {
            throw new ArgumentException("Porta invalida: '" + especificacao + "'. Use -p 8080:80 ou -p 80.");
        }

        if (!IPAddress.TryParse(ip, out var endereco) || endereco.ToString() != ip)
        {
            throw new ArgumentException("Endereco invalido em '" + especificacao + "': '" + ip + "'.");
        }

        return new MapeamentoPorta
        {
            Ip = ip,
            PortaHost = LerPorta(host.Length == 0 ? "0" : host, especificacao, true),
            PortaContainer = LerPorta(container, especificacao, false)
        };
    }

    private static int LerPorta(string texto, string especificacao, bool aceitaZero)
    {
        if (int.TryParse(texto, out var porta) && porta <= 65535 && (porta > 0 || (aceitaZero && porta == 0)))
        {
            return porta;
        }

        throw new ArgumentException("Porta invalida em '" + especificacao + "': '" + texto + "'.");
    }
}
