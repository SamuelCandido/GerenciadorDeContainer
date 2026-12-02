using System.Net;
using MiniDocker.Nucleo.Modelos;

namespace MiniDocker.Nucleo.Rede;

public sealed class RedeConteiner : IDisposable
{
    private readonly List<ProxyTcp> proxies;

    private RedeConteiner(List<ProxyTcp> proxies, List<MapeamentoPorta> mapeamentos)
    {
        this.proxies = proxies;
        Mapeamentos = mapeamentos;
    }

    public IReadOnlyList<MapeamentoPorta> Mapeamentos { get; }

    public long Conexoes
    {
        get { return proxies.Sum(p => p.Conexoes); }
    }

    public static RedeConteiner Abrir(IEnumerable<MapeamentoPorta> portas)
    {
        var proxies = new List<ProxyTcp>();
        var mapeamentos = new List<MapeamentoPorta>();

        try
        {
            foreach (var porta in portas)
            {
                var interna = ProxyTcp.SortearPortaLivre();
                var proxy = new ProxyTcp(IPAddress.Parse(porta.Ip), porta.PortaHost, interna);
                proxies.Add(proxy);
                mapeamentos.Add(porta with { PortaHostAtual = proxy.PortaHost, PortaInterna = interna });
            }
        }
        catch
        {
            foreach (var proxy in proxies)
            {
                proxy.Dispose();
            }

            throw;
        }

        return new RedeConteiner(proxies, mapeamentos);
    }

    public void Dispose()
    {
        foreach (var proxy in proxies)
        {
            proxy.Dispose();
        }
    }
}
