using System.Net;
using System.Net.Sockets;

namespace MiniDocker.Nucleo.Rede;

// Proxy TCP no processo dono do container: publica a porta do host e repassa para a porta interna.
public sealed class ProxyTcp : IDisposable
{
    private readonly TcpListener ouvinte;
    private readonly int portaDestino;
    private readonly CancellationTokenSource cancelamento = new CancellationTokenSource();
    private readonly Task aceitando;
    private long conexoes;
    private long bytes;

    public ProxyTcp(IPAddress ip, int portaHost, int portaDestino)
    {
        this.portaDestino = portaDestino;
        ouvinte = new TcpListener(ip, portaHost);
        try
        {
            ouvinte.Start();
        }
        catch (SocketException excecao) when (excecao.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            throw new InvalidOperationException(
                "A porta " + portaHost + " do host ja esta em uso por outro programa ou container.", excecao);
        }

        aceitando = Task.Run(AceitarAsync);
    }

    public int PortaHost
    {
        get { return ((IPEndPoint)ouvinte.LocalEndpoint).Port; }
    }

    public long Conexoes
    {
        get { return Interlocked.Read(ref conexoes); }
    }

    public long BytesTransferidos
    {
        get { return Interlocked.Read(ref bytes); }
    }

    public static int SortearPortaLivre()
    {
        var temporario = new TcpListener(IPAddress.Loopback, 0);
        temporario.Start();
        var porta = ((IPEndPoint)temporario.LocalEndpoint).Port;
        temporario.Stop();
        return porta;
    }

    private async Task AceitarAsync()
    {
        while (!cancelamento.IsCancellationRequested)
        {
            TcpClient cliente;
            try
            {
                cliente = await ouvinte.AcceptTcpClientAsync(cancelamento.Token);
            }
            catch (Exception) when (cancelamento.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }

            Interlocked.Increment(ref conexoes);
            _ = Task.Run(() => EncaminharAsync(cliente));
        }
    }

    private async Task EncaminharAsync(TcpClient cliente)
    {
        using (cliente)
        using (var destino = new TcpClient())
        {
            try
            {
                await destino.ConnectAsync(IPAddress.Loopback, portaDestino, cancelamento.Token);
            }
            catch (Exception)
            {
                return;
            }

            await Task.WhenAll(
                BombearAsync(cliente.Client, destino.Client),
                BombearAsync(destino.Client, cliente.Client));
        }
    }

    private async Task BombearAsync(Socket origem, Socket destino)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            int lidos;
            while ((lidos = await origem.ReceiveAsync(buffer, SocketFlags.None, cancelamento.Token)) > 0)
            {
                await destino.SendAsync(buffer.AsMemory(0, lidos), SocketFlags.None, cancelamento.Token);
                Interlocked.Add(ref bytes, lidos);
            }

            destino.Shutdown(SocketShutdown.Send);
        }
        catch (Exception)
        {
            // Conexao encerrada por um dos lados.
        }
    }

    public void Dispose()
    {
        cancelamento.Cancel();
        ouvinte.Stop();
        try
        {
            aceitando.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        cancelamento.Dispose();
    }
}
