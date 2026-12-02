using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using MiniDocker.Nucleo.Compose;
using MiniDocker.Nucleo.Modelos;
using MiniDocker.Nucleo.Servicos;

namespace MiniDocker.Cli;

internal class Program
{
    private static readonly ServicoConteiner Servico = new ServicoConteiner();
    private static readonly ServicoImagem Imagens = new ServicoImagem();
    private static readonly ServicoVolume Volumes = new ServicoVolume();

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] == "help" || args[0] == "--help" || args[0] == "-h")
            {
                ExibirAjuda();
                return 0;
            }

            var resto = args.Skip(1).ToArray();
            switch (args[0])
            {
                case "run":
                    return CriarOuExecutar(resto, true);
                case "create":
                    return CriarOuExecutar(resto, false);
                case "start":
                    return Iniciar(resto);
                case "stop":
                    return ParaCada(resto, nome => Servico.Parar(nome));
                case "restart":
                    return ParaCada(resto, Reiniciar);
                case "rm":
                    var remocao = LinhaComando.Analisar(resto, new[] { "-f", "--force" }, Array.Empty<string>());
                    var forcar = remocao.Tem("-f", "--force");
                    return ParaCada(remocao.Posicionais, nome => Servico.Remover(nome, forcar));
                case "ps":
                    return Listar(resto);
                case "logs":
                    return Logs(resto);
                case "exec":
                    return Exec(resto);
                case "stats":
                    return Stats(resto);
                case "inspect":
                    return Inspecionar(resto);
                case "build":
                    return Build(resto);
                case "images":
                    return ListarImagens(resto);
                case "rmi":
                    return ParaCada(resto, nome => Imagens.Remover(nome));
                case "commit":
                    return Commit(resto);
                case "save":
                    return Salvar(resto);
                case "load":
                    return Carregar(resto);
                case "volume":
                    return Volume(resto);
                case "scale":
                    return Escalar(resto);
                case "events":
                    return Eventos(resto);
                case "port":
                    return Portas(resto);
                case "compose":
                    return Compose(resto);
                case "__shim":
                    return Shim(resto);
                default:
                    Console.Error.WriteLine("Comando desconhecido: '" + args[0] + "'.");
                    ExibirAjuda();
                    return 1;
            }
        }
        catch (Exception excecao)
        {
            Console.Error.WriteLine("Erro: " + excecao.Message);
            return 1;
        }
    }

    private static int CriarOuExecutar(string[] argumentos, bool executar)
    {
        string[] flags = executar
            ? new[] { "-d", "--detach", "--rm", "-i", "-t", "-it", "--privileged" }
            : new[] { "--rm", "--privileged" };

        string[] comValor =
        {
            "--name", "-e", "--env", "-m", "--memory", "--cpus", "--pids-limit",
            "-v", "--volume", "--restart", "--replicas", "-p", "--publish"
        };

        var linha = LinhaComando.Analisar(argumentos, flags, comValor, true);

        if (linha.Posicionais.Count == 0)
        {
            throw new ArgumentException("Informe a imagem. Ex.: minidocker run scratch echo ola");
        }

        var desanexado = linha.Tem("-d", "--detach");
        var interativo = linha.Tem("-i", "-t", "-it");
        if (desanexado && interativo)
        {
            throw new ArgumentException("As opcoes -d e -it nao podem ser usadas juntas.");
        }

        var textoReinicio = linha.Valor("--restart");
        var opcoes = new OpcoesConteiner
        {
            Limites = LerLimites(linha),
            Ambiente = LerAmbiente(linha),
            RemoverAoFinalizar = linha.Tem("--rm"),
            Volumes = linha.Valores("-v", "--volume").ToList(),
            Portas = linha.Valores("-p", "--publish").ToList(),
            Privilegiado = linha.Tem("--privileged"),
            Reinicio = textoReinicio != null ? PoliticaReinicio.Interpretar(textoReinicio) : PoliticaReinicio.Nunca
        };

        var comando = linha.Posicionais.Count > 1 ? string.Join(' ', linha.Posicionais.Skip(1)) : null;

        var textoReplicas = linha.Valor("--replicas");
        if (textoReplicas != null)
        {
            if (executar && !desanexado)
            {
                throw new ArgumentException("--replicas roda em segundo plano: use run -d --replicas N.");
            }

            return CriarReplicas(linha, opcoes, comando, textoReplicas, executar);
        }

        var conteiner = Servico.Criar(linha.Valor("--name"), linha.Posicionais[0], comando, opcoes);

        if (!executar)
        {
            Console.WriteLine(conteiner.Id);
            return 0;
        }

        if (desanexado)
        {
            IniciarEmSegundoPlano(conteiner);
            Console.WriteLine(conteiner.Id);
            return 0;
        }

        return IniciarAnexado(conteiner.Nome, interativo);
    }

    private static int CriarReplicas(LinhaComando linha, OpcoesConteiner opcoes, string? comando, string texto, bool iniciar)
    {
        var grupo = linha.Valor("--name");
        if (grupo == null)
        {
            throw new ArgumentException("Com --replicas, informe o nome do grupo com --name.");
        }

        if (!int.TryParse(texto, out var quantidade) || quantidade < 1)
        {
            throw new ArgumentException("--replicas invalido: '" + texto + "'.");
        }

        var portas = opcoes.Portas.Select(MapeamentoPorta.Interpretar);
        ServicoConteiner.ValidarPortasDoGrupo(portas, quantidade);

        if (Servico.ListarGrupo(grupo).Count > 0)
        {
            throw new InvalidOperationException("O grupo '" + grupo + "' ja existe. Use: minidocker scale " + grupo + "=" + quantidade);
        }

        var opcoesGrupo = opcoes with { Grupo = grupo };
        var replicas = new List<Conteiner>();
        for (var indice = 1; indice <= quantidade; indice++)
        {
            replicas.Add(Servico.Criar(ServicoConteiner.NomeReplica(grupo, indice), linha.Posicionais[0], comando, opcoesGrupo));
        }

        foreach (var replica in replicas)
        {
            if (iniciar)
            {
                IniciarEmSegundoPlano(replica);
            }

            Console.WriteLine(replica.Nome);
        }

        return 0;
    }

    private static int Escalar(string[] argumentos)
    {
        if (argumentos.Length == 0)
        {
            throw new ArgumentException("Uso: minidocker scale GRUPO=N [GRUPO=N...]");
        }

        foreach (var pedido in argumentos)
        {
            var igual = pedido.IndexOf('=');
            if (igual <= 0 || !int.TryParse(pedido.Substring(igual + 1), out var quantidade))
            {
                throw new ArgumentException("Uso: minidocker scale GRUPO=N (recebido '" + pedido + "').");
            }

            var grupo = pedido.Substring(0, igual);
            var antes = Servico.ListarGrupo(grupo).Select(c => c.Nome).ToHashSet();
            var novas = Servico.Escalar(grupo, quantidade);
            var atuais = Servico.ListarGrupo(grupo);

            foreach (var removida in antes)
            {
                if (!atuais.Any(c => c.Nome == removida))
                {
                    Console.WriteLine("- " + removida + " removida");
                }
            }

            foreach (var replica in atuais)
            {
                if (replica.Estado != EstadoConteiner.Executando)
                {
                    IniciarEmSegundoPlano(replica);
                    var msg = novas.Any(n => n.Nome == replica.Nome) ? "+ " + replica.Nome + " criada" : "> " + replica.Nome + " iniciada";
                    Console.WriteLine(msg);
                }
            }

            Console.WriteLine(grupo + ": " + atuais.Count + " replica(s)");
        }

        return 0;
    }

    private static int Eventos(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-f", "--follow", "--erros" }, Array.Empty<string>());
        var filtro = linha.Posicionais.ToHashSet();
        var soErros = linha.Tem("--erros");
        var registro = new RegistroEventos();

        Action<Evento> imprimir = evento =>
        {
            if ((filtro.Count == 0 || filtro.Contains(evento.Conteiner)) && (!soErros || evento.EhErro))
            {
                Console.WriteLine(evento.EhErro ? evento + "  <<<" : evento.ToString());
            }
        };

        var posicao = registro.Ler(0, imprimir);
        if (!linha.Tem("-f", "--follow"))
        {
            return 0;
        }

        using (var cancelamento = new CancellationTokenSource())
        {
            Console.CancelKeyPress += (_, evento) =>
            {
                evento.Cancel = true;
                cancelamento.Cancel();
            };

            while (!cancelamento.Token.WaitHandle.WaitOne(300))
            {
                posicao = registro.Ler(posicao, imprimir);
            }
        }

        return 0;
    }

    private static int Iniciar(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-a", "--attach" }, Array.Empty<string>());
        if (linha.Tem("-a", "--attach"))
        {
            if (linha.Posicionais.Count != 1)
            {
                throw new ArgumentException("start -a aceita um unico container.");
            }

            return IniciarAnexado(linha.Posicionais[0], false);
        }

        return ParaCada(linha.Posicionais, nome => IniciarEmSegundoPlano(Servico.Obter(nome)));
    }

    private static void Reiniciar(string nome)
    {
        if (Servico.Obter(nome).Estado == EstadoConteiner.Executando)
        {
            Servico.Parar(nome);
        }

        IniciarEmSegundoPlano(Servico.Obter(nome));
    }

    private static int IniciarAnexado(string nome, bool interativo)
    {
        Console.CancelKeyPress += (_, evento) =>
        {
            evento.Cancel = true;
            if (!interativo)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Servico.Parar(nome);
                    }
                    catch (Exception)
                    {
                    }
                });
            }
        };

        var conteiner = Servico.Iniciar(nome, Console.WriteLine, interativo);
        return conteiner.CodigoSaida ?? 1;
    }

    // Lanca o proprio binario como __shim para manter o Job Object vivo em segundo plano.
    private static void IniciarEmSegundoPlano(Conteiner conteiner)
    {
        if (conteiner.Estado == EstadoConteiner.Executando)
        {
            throw new InvalidOperationException("O container '" + conteiner.Nome + "' ja esta em execucao.");
        }

        var informacoes = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        {
            informacoes.ArgumentList.Add(typeof(Program).Assembly.Location);
        }

        informacoes.ArgumentList.Add("__shim");
        informacoes.ArgumentList.Add(conteiner.Nome);

        using (var shim = Process.Start(informacoes)!)
        {
            shim.StandardInput.Close();
            shim.StandardOutput.Close();
            shim.StandardError.Close();

            var anterior = conteiner.IniciadoEm;
            var limite = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < limite)
            {
                if (Iniciou(conteiner.Nome, anterior))
                {
                    return;
                }

                if (shim.HasExited)
                {
                    if (Iniciou(conteiner.Nome, anterior))
                    {
                        return;
                    }

                    throw new InvalidOperationException(
                        "Falha ao iniciar '" + conteiner.Nome + "'. Veja: minidocker logs " + conteiner.Nome);
                }

                Thread.Sleep(50);
            }
        }

        throw new TimeoutException("O container '" + conteiner.Nome + "' demorou demais para iniciar.");
    }

    private static bool Iniciou(string nome, DateTime? inicioAnterior)
    {
        try
        {
            return Servico.Obter(nome).IniciadoEm != inicioAnterior;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static int Shim(string[] argumentos)
    {
        var conteiner = Servico.Iniciar(argumentos[0]);
        return conteiner.CodigoSaida ?? 1;
    }

    private static int Listar(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-a", "--all", "-q", "--quiet" }, Array.Empty<string>());
        var incluirTodos = linha.Tem("-a", "--all");

        var conteineres = Servico.Listar()
            .Where(c => incluirTodos || c.Estado == EstadoConteiner.Executando)
            .OrderByDescending(c => c.CriadoEm)
            .ToList();

        if (linha.Tem("-q", "--quiet"))
        {
            foreach (var c in conteineres)
            {
                Console.WriteLine(c.Id);
            }

            return 0;
        }

        ImprimirConteineres(conteineres);
        return 0;
    }

    private static int Logs(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-f", "--follow", "-t", "--timestamps" }, Array.Empty<string>());
        if (linha.Posicionais.Count == 0)
        {
            throw new ArgumentException("Uso: minidocker logs [-f] [-t] CONTAINER|GRUPO...");
        }

        var nomes = new List<string>();
        foreach (var nome in linha.Posicionais)
        {
            try
            {
                nomes.Add(Servico.Obter(nome).Nome);
            }
            catch (InvalidOperationException)
            {
                var grupo = Servico.ListarGrupo(nome);
                if (grupo.Count == 0)
                {
                    throw;
                }

                foreach (var item in grupo)
                {
                    nomes.Add(item.Nome);
                }
            }
        }

        MostrarLogs(nomes, linha.Tem("-f", "--follow"), linha.Tem("-t", "--timestamps"));
        return 0;
    }

    private static void MostrarLogs(IReadOnlyList<string> nomes, bool seguir, bool horario)
    {
        using (var cancelamento = new CancellationTokenSource())
        {
            Console.CancelKeyPress += (_, evento) =>
            {
                evento.Cancel = true;
                cancelamento.Cancel();
            };

            ConsoleColor[] cores =
            {
                ConsoleColor.Cyan, ConsoleColor.Yellow, ConsoleColor.Green,
                ConsoleColor.Magenta, ConsoleColor.Blue, ConsoleColor.Red
            };
            var largura = nomes.Max(n => n.Length);
            var varios = nomes.Count > 1;

            Servico.LerLogs(nomes, seguir, linhaLog =>
            {
                var momento = "";
                if (horario && linhaLog.Momento.HasValue)
                {
                    momento = linhaLog.Momento.Value.ToLocalTime().ToString("HH:mm:ss.fff") + " ";
                }

                if (varios)
                {
                    Console.ForegroundColor = cores[IndiceDe(nomes, linhaLog.Conteiner) % cores.Length];
                    Console.Write(linhaLog.Conteiner.PadRight(largura) + " | ");
                    Console.ResetColor();
                }

                Console.WriteLine(momento + linhaLog.Texto);
            }, cancelamento.Token);
        }
    }

    private static int IndiceDe(IReadOnlyList<string> lista, string item)
    {
        for (var i = 0; i < lista.Count; i++)
        {
            if (lista[i] == item)
            {
                return i;
            }
        }

        return 0;
    }

    private static int Portas(string[] argumentos)
    {
        if (argumentos.Length != 1)
        {
            throw new ArgumentException("Uso: minidocker port CONTAINER");
        }

        var conteiner = Servico.Obter(argumentos[0]);
        if (conteiner.Estado != EstadoConteiner.Executando)
        {
            throw new InvalidOperationException("O container '" + conteiner.Nome + "' nao esta em execucao.");
        }

        foreach (var porta in conteiner.Portas)
        {
            Console.WriteLine(porta.PortaContainer + "/tcp -> " + porta.Ip + ":" + porta.PortaHostAtual + "   (interna " + porta.PortaInterna + ")");
        }

        return 0;
    }

    private static int Compose(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-f", "--follow", "-t", "--timestamps" }, new[] { "--file", "-F" });
        var arquivo = linha.Valor("--file", "-F") ?? ArquivoCompose.NomePadrao;
        var subcomando = linha.Posicionais.Count > 0 ? linha.Posicionais[0] : "";
        var definicao = ArquivoCompose.Ler(arquivo);
        var compose = new ServicoCompose(Servico, Imagens);

        switch (subcomando)
        {
            case "up":
                Console.WriteLine("Projeto " + definicao.Projeto + ": " + string.Join(" -> ", definicao.Servicos.Select(s => s.Nome)));
                foreach (var conteiner in compose.Subir(definicao, Console.WriteLine))
                {
                    if (Servico.Obter(conteiner.Nome).Estado != EstadoConteiner.Executando)
                    {
                        IniciarEmSegundoPlano(Servico.Obter(conteiner.Nome));
                        Console.WriteLine("[" + conteiner.Grupo + "] " + conteiner.Nome + " iniciado");
                    }
                }

                ImprimirConteineres(compose.ListarProjeto(definicao.Projeto));
                return 0;

            case "down":
                foreach (var nome in compose.Derrubar(definicao.Projeto))
                {
                    Console.WriteLine(nome + " removido");
                }

                Console.WriteLine("Volumes e imagens foram mantidos.");
                return 0;

            case "ps":
                ImprimirConteineres(compose.ListarProjeto(definicao.Projeto));
                return 0;

            case "logs":
                var doProjeto = compose.ListarProjeto(definicao.Projeto);
                var nomes = new List<string>();
                if (linha.Posicionais.Count > 1)
                {
                    var servicos = linha.Posicionais.Skip(1).ToHashSet();
                    foreach (var c in doProjeto)
                    {
                        if (c.Grupo != null && servicos.Contains(c.Grupo))
                        {
                            nomes.Add(c.Nome);
                        }
                    }
                }
                else
                {
                    foreach (var c in doProjeto)
                    {
                        nomes.Add(c.Nome);
                    }
                }

                if (nomes.Count == 0)
                {
                    throw new InvalidOperationException("O projeto '" + definicao.Projeto + "' nao tem containers. Use: minidocker compose up");
                }

                MostrarLogs(nomes, linha.Tem("-f", "--follow"), linha.Tem("-t", "--timestamps"));
                return 0;

            case "config":
                Console.WriteLine("projeto: " + definicao.Projeto + "  (pasta " + definicao.Diretorio + ")");
                foreach (var s in definicao.Servicos)
                {
                    var texto = "[" + s.Nome + "] imagem=" + s.Imagem + " replicas=" + s.Replicas;
                    if (s.Build != null)
                    {
                        texto += " build=" + s.Build;
                    }
                    if (s.Portas.Count > 0)
                    {
                        texto += " portas=" + string.Join(",", s.Portas);
                    }
                    if (s.Volumes.Count > 0)
                    {
                        texto += " volumes=" + string.Join(",", s.Volumes);
                    }
                    if (s.DependeDe.Count > 0)
                    {
                        texto += " depende=" + string.Join(",", s.DependeDe);
                    }

                    Console.WriteLine(texto);
                }

                return 0;

            default:
                throw new ArgumentException("Uso: minidocker compose [--file ARQUIVO] up | down | ps | logs [-f] [SERVICO...] | config");
        }
    }

    private static int Exec(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-i", "-t", "-it" }, Array.Empty<string>(), true);
        if (linha.Posicionais.Count < 2)
        {
            throw new ArgumentException("Uso: minidocker exec CONTAINER COMANDO");
        }

        Console.CancelKeyPress += (_, evento) => evento.Cancel = true;
        return Servico.ExecutarNoConteiner(linha.Posicionais[0], string.Join(' ', linha.Posicionais.Skip(1)));
    }

    private static int Stats(string[] argumentos)
    {
        var nomes = argumentos.Length > 0
            ? argumentos.ToList()
            : Servico.Listar().Where(c => c.Estado == EstadoConteiner.Executando).Select(c => c.Nome).ToList();

        var intervalo = TimeSpan.FromMilliseconds(500);
        var antes = new Dictionary<string, ContabilidadeTrabalho?>();
        foreach (var nome in nomes)
        {
            antes[nome] = TentarEstatisticas(nome);
        }

        Thread.Sleep(intervalo);

        var linhas = new List<string[]>();
        foreach (var nome in nomes)
        {
            var primeira = antes[nome];
            var segunda = TentarEstatisticas(nome);
            if (primeira == null || segunda == null)
            {
                continue;
            }

            var conteiner = Servico.Obter(nome);
            var cpu = (segunda.TempoCpuMs - primeira.TempoCpuMs) / intervalo.TotalMilliseconds * 100;
            var limiteMemoria = conteiner.Limites.MemoriaMaximaBytes.HasValue
                ? FormatarBytes(conteiner.Limites.MemoriaMaximaBytes.Value)
                : "-";
            var limiteProcessos = conteiner.Limites.ProcessosMaximos.HasValue
                ? conteiner.Limites.ProcessosMaximos.Value.ToString()
                : "-";

            linhas.Add(new[]
            {
                conteiner.Id,
                conteiner.Nome,
                string.Format("{0:F1}%", cpu),
                FormatarBytes(segunda.PicoMemoriaBytes) + " / " + limiteMemoria,
                segunda.ProcessosAtivos + " / " + limiteProcessos,
                segunda.TotalProcessos.ToString()
            });
        }

        ImprimirTabela(
            new[] { "CONTAINER ID", "NOME", "CPU %", "MEM PICO / LIMITE", "PROCS / LIMITE", "PROCS CRIADOS" },
            linhas);
        return 0;
    }

    private static ContabilidadeTrabalho? TentarEstatisticas(string nome)
    {
        try
        {
            return Servico.Estatisticas(nome);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static int Inspecionar(string[] argumentos)
    {
        if (argumentos.Length == 0)
        {
            throw new ArgumentException("Uso: minidocker inspect CONTAINER|IMAGEM...");
        }

        var objetos = new List<object>();
        foreach (var nome in argumentos)
        {
            try
            {
                objetos.Add(Servico.Obter(nome));
            }
            catch (InvalidOperationException)
            {
                objetos.Add(Imagens.Obter(nome));
            }
        }

        var opcoes = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        Console.WriteLine(JsonSerializer.Serialize(objetos, opcoes));
        return 0;
    }

    private static int Build(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, Array.Empty<string>(), new[] { "-t", "--tag", "-f", "--file", "--cmd", "-e", "--env" });
        var referencia = linha.Valor("-t", "--tag");
        if (referencia == null)
        {
            throw new ArgumentException("Informe o nome da imagem com -t. Ex.: minidocker build -t app PASTA");
        }

        var contexto = linha.Posicionais.Count > 0 ? linha.Posicionais[0] : ".";

        var imagem = Imagens.Construir(contexto, referencia, linha.Valor("-f", "--file"), Console.WriteLine,
            linha.Valor("--cmd"), LerAmbiente(linha));

        Console.WriteLine("Imagem " + imagem.Id + " construida como " + imagem.Referencia);
        if (imagem.Comando != null)
        {
            Console.WriteLine("Comando padrao: " + imagem.Comando);
        }
        else
        {
            Console.WriteLine("Aviso: a imagem nao tem comando padrao. Informe no run (minidocker run " + imagem.Repositorio + " COMANDO) ou use --cmd no build.");
        }

        return 0;
    }

    private static int Volume(string[] argumentos)
    {
        var subcomando = argumentos.Length > 0 ? argumentos[0] : "ls";
        var resto = argumentos.Length > 0 ? argumentos.Skip(1).ToArray() : Array.Empty<string>();

        switch (subcomando)
        {
            case "ls":
                var linhas = new List<string[]>();
                foreach (var v in Volumes.Listar())
                {
                    linhas.Add(new[]
                    {
                        v.Nome,
                        FormatarBytes(v.TamanhoBytes),
                        v.Conteineres.Count > 0 ? string.Join(",", v.Conteineres) : "-",
                        v.Caminho
                    });
                }

                ImprimirTabela(new[] { "VOLUME", "TAMANHO", "USADO POR", "CAMINHO" }, linhas);
                return 0;

            case "create":
                return ParaCada(resto, nome => Volumes.Criar(nome));

            case "rm":
                return ParaCada(resto, Volumes.Remover);

            case "inspect":
                if (resto.Length == 0)
                {
                    throw new ArgumentException("Uso: minidocker volume inspect NOME...");
                }

                var lista = new List<InfoVolume>();
                foreach (var nome in resto)
                {
                    lista.Add(Volumes.Obter(nome));
                }

                var opcoes = new JsonSerializerOptions { WriteIndented = true };
                Console.WriteLine(JsonSerializer.Serialize(lista, opcoes));
                return 0;

            default:
                throw new ArgumentException("Uso: minidocker volume ls | create NOME | rm NOME | inspect NOME");
        }
    }

    private static int ListarImagens(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, new[] { "-q", "--quiet" }, Array.Empty<string>());
        var lista = Imagens.Listar();

        if (linha.Tem("-q", "--quiet"))
        {
            foreach (var imagem in lista)
            {
                Console.WriteLine(imagem.Id);
            }

            return 0;
        }

        var linhas = new List<string[]>();
        foreach (var i in lista)
        {
            linhas.Add(new[]
            {
                i.Repositorio,
                i.Tag,
                i.Id,
                i.Comando != null ? "\"" + Truncar(i.Comando, 24) + "\"" : "-",
                "ha " + Decorrido(i.CriadaEm),
                FormatarBytes(i.TamanhoBytes)
            });
        }

        ImprimirTabela(new[] { "REPOSITORIO", "TAG", "IMAGE ID", "COMANDO", "CRIADA", "TAMANHO" }, linhas);
        return 0;
    }

    private static int Commit(string[] argumentos)
    {
        if (argumentos.Length != 2)
        {
            throw new ArgumentException("Uso: minidocker commit CONTAINER IMAGEM[:TAG]");
        }

        var imagem = Imagens.Commit(Servico.Obter(argumentos[0]), argumentos[1]);
        Console.WriteLine(imagem.Id);
        return 0;
    }

    private static int Salvar(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, Array.Empty<string>(), new[] { "-o", "--output" });
        var arquivo = linha.Valor("-o", "--output");
        if (arquivo == null || linha.Posicionais.Count != 1)
        {
            throw new ArgumentException("Uso: minidocker save -o ARQUIVO.zip IMAGEM");
        }

        Imagens.Exportar(linha.Posicionais[0], arquivo);
        return 0;
    }

    private static int Carregar(string[] argumentos)
    {
        var linha = LinhaComando.Analisar(argumentos, Array.Empty<string>(), new[] { "-i", "--input" });
        var arquivo = linha.Valor("-i", "--input");
        if (arquivo == null)
        {
            throw new ArgumentException("Uso: minidocker load -i ARQUIVO.zip");
        }

        var imagem = Imagens.Importar(arquivo);
        Console.WriteLine("Imagem carregada: " + imagem.Referencia + " (" + imagem.Id + ")");
        return 0;
    }

    private static int ParaCada(IEnumerable<string> nomes, Action<string> acao)
    {
        var lista = nomes.ToList();
        if (lista.Count == 0)
        {
            throw new ArgumentException("Informe ao menos um nome.");
        }

        var codigo = 0;
        foreach (var nome in lista)
        {
            try
            {
                acao(nome);
                Console.WriteLine(nome);
            }
            catch (Exception excecao)
            {
                Console.Error.WriteLine("Erro: " + excecao.Message);
                codigo = 1;
            }
        }

        return codigo;
    }

    private static LimitesRecursos LerLimites(LinhaComando linha)
    {
        var memoria = linha.Valor("-m", "--memory");
        var cpus = linha.Valor("--cpus");
        var processos = linha.Valor("--pids-limit");

        return new LimitesRecursos
        {
            MemoriaMaximaBytes = memoria != null ? Unidades.LerBytes(memoria) : null,
            PercentualMaximoCpu = cpus != null ? Unidades.LerPercentualCpu(cpus) : null,
            ProcessosMaximos = processos != null ? Unidades.LerInteiro(processos, "--pids-limit") : null
        };
    }

    private static Dictionary<string, string> LerAmbiente(LinhaComando linha)
    {
        var ambiente = new Dictionary<string, string>();
        foreach (var definicao in linha.Valores("-e", "--env"))
        {
            var igual = definicao.IndexOf('=');
            if (igual > 0)
            {
                ambiente[definicao.Substring(0, igual)] = definicao.Substring(igual + 1);
            }
            else
            {
                var valor = Environment.GetEnvironmentVariable(definicao);
                if (valor != null)
                {
                    ambiente[definicao] = valor;
                }
            }
        }

        return ambiente;
    }

    private static void ImprimirConteineres(IEnumerable<Conteiner> conteineres)
    {
        var linhas = new List<string[]>();
        foreach (var c in conteineres)
        {
            var portas = c.Estado == EstadoConteiner.Executando && c.Portas.Count > 0
                ? string.Join(", ", c.Portas.Select(p => p.Descrever()))
                : "";

            linhas.Add(new[]
            {
                c.Id,
                c.Imagem,
                "\"" + Truncar(c.Comando, 24) + "\"",
                "ha " + Decorrido(c.CriadoEm),
                Status(c),
                portas,
                c.Nome
            });
        }

        ImprimirTabela(
            new[] { "CONTAINER ID", "IMAGEM", "COMANDO", "CRIADO", "STATUS", "PORTAS", "NOME" },
            linhas);
    }

    private static string Status(Conteiner conteiner)
    {
        if (conteiner.Estado == EstadoConteiner.Executando)
        {
            if (conteiner.Reinicios > 0)
            {
                return "Executando ha " + Decorrido(conteiner.IniciadoEm) + ", " +
                    conteiner.Reinicios + " reinicio(s) - ultimo: " + conteiner.MotivoTermino;
            }

            return "Executando ha " + Decorrido(conteiner.IniciadoEm);
        }

        if (conteiner.Estado == EstadoConteiner.Criado)
        {
            return "Criado";
        }

        var codigo = conteiner.CodigoSaida.HasValue ? conteiner.CodigoSaida.Value.ToString() : "?";
        if (conteiner.Estado == EstadoConteiner.Parado)
        {
            return "Parado (" + codigo + ") ha " + Decorrido(conteiner.FinalizadoEm);
        }

        if (conteiner.MotivoTermino != null)
        {
            return conteiner.Estado + " (" + codigo + ": " + conteiner.MotivoTermino + ") ha " + Decorrido(conteiner.FinalizadoEm);
        }

        return conteiner.Estado + " (" + codigo + ") ha " + Decorrido(conteiner.FinalizadoEm);
    }

    private static string Decorrido(DateTime? instante)
    {
        if (!instante.HasValue)
        {
            return "?";
        }

        var tempo = DateTime.UtcNow - instante.Value;
        if (tempo.TotalSeconds < 60)
        {
            return (int)tempo.TotalSeconds + " s";
        }
        if (tempo.TotalMinutes < 60)
        {
            return (int)tempo.TotalMinutes + " min";
        }
        if (tempo.TotalHours < 24)
        {
            return (int)tempo.TotalHours + " h";
        }

        return (int)tempo.TotalDays + " dias";
    }

    private static string FormatarBytes(long bytes)
    {
        string[] unidades = { "B", "KB", "MB", "GB" };
        double valor = bytes;
        var indice = 0;
        while (valor >= 1024 && indice < unidades.Length - 1)
        {
            valor /= 1024;
            indice++;
        }

        return indice == 0 ? bytes + " B" : string.Format("{0:F1} {1}", valor, unidades[indice]);
    }

    private static string Truncar(string texto, int tamanho)
    {
        if (texto.Length <= tamanho)
        {
            return texto;
        }

        return texto.Substring(0, tamanho - 1) + "…";
    }

    private static void ImprimirTabela(string[] cabecalho, IEnumerable<string[]> linhas)
    {
        var todas = linhas.Prepend(cabecalho).ToList();
        var larguras = new int[cabecalho.Length];
        for (var col = 0; col < cabecalho.Length; col++)
        {
            var max = 0;
            foreach (var linha in todas)
            {
                if (linha[col].Length > max)
                {
                    max = linha[col].Length;
                }
            }

            larguras[col] = max;
        }

        foreach (var linha in todas)
        {
            var celulas = new string[linha.Length];
            for (var col = 0; col < linha.Length; col++)
            {
                celulas[col] = col == linha.Length - 1 ? linha[col] : linha[col].PadRight(larguras[col]);
            }

            Console.WriteLine(string.Join("   ", celulas));
        }
    }

    private static void ExibirAjuda()
    {
        Console.WriteLine("""
		Uso: minidocker COMANDO [OPCOES]

		Containers:
		  run [OPCOES] IMAGEM [COMANDO]   Cria e executa um container
		      -d, --detach                  em segundo plano (imprime o id)
		      -it                           interativo, ligado a este console
		      --name NOME                   nome do container (padrao: gerado)
		      -e, --env CHAVE=valor         variavel de ambiente (repetivel)
		      -m, --memory 256m             limite de memoria
		      --cpus 0.5                    limite de CPU, em nucleos
		      --pids-limit 10               limite de processos vivos
		      -v PASTA:DESTINO              monta uma pasta do host no container (repetivel)
		      -v VOLUME:DESTINO             monta um volume nomeado (criado se nao existir)
		      --privileged                  sem confinamento: pode escrever fora do container
		      --restart on-failure[:N]      reinicia se terminar com erro (always: sempre)
		      --replicas N                  cria N copias (NOME-1..NOME-N); exige -d e --name
		      -p 8080:80                    publica a porta 80 do container em 127.0.0.1:8080
		      -p 80                         idem, numa porta do host sorteada
		      --rm                          remove o container ao terminar
		  create [OPCOES] IMAGEM [COMANDO] Cria sem executar
		  start [-a] CONTAINER...          Inicia (em segundo plano; -a anexa)
		  stop CONTAINER...                Encerra o grupo de processos
		  restart CONTAINER...             Para e inicia de novo
		  rm [-f] CONTAINER...             Remove (-f para antes, se preciso)
		  ps [-a] [-q]                     Lista os em execucao (-a: todos)
		  logs [-f] [-t] NOME...           Mostra a saida (-f: acompanha; -t: horario)
		                                   NOME pode ser um grupo: junta as replicas
		  port CONTAINER                   Portas publicadas
		  exec CONTAINER COMANDO           Executa um comando dentro do container
		  stats [CONTAINER...]             Consumo ao vivo, lido do Job Object
		  inspect NOME...                  Detalhes em JSON (container ou imagem)
		  scale GRUPO=N                    Ajusta o numero de replicas de um grupo
		  events [-f] [--erros] [NOME...]  Historico de eventos e erros (-f: acompanha)

		Imagens:
		  build -t NOME[:TAG] PASTA        Transforma a pasta numa imagem
		      --cmd COMANDO                 comando padrao (sem isso: o unico .bat/.cmd/.exe da pasta)
		      -e CHAVE=valor                variavel padrao (repetivel)
		      -f ARQUIVO                    usa um MiniDockerfile (opcional; so para RUN/FROM)
		  images [-q]                      Lista as imagens
		  rmi IMAGEM...                    Remove imagens
		  commit CONTAINER NOME[:TAG]      Cria uma imagem a partir de um container
		  save -o ARQUIVO.zip IMAGEM       Exporta uma imagem
		  load -i ARQUIVO.zip              Importa uma imagem

		Compose (arquivo minicompose.ini; outro com --file ARQUIVO):
		  compose up                       Constroi, cria e inicia todos os servicos
		  compose down                     Para e remove os containers do projeto
		  compose ps                       Containers do projeto
		  compose logs [-f] [-t] [SERVICO...] Logs de todos os servicos, juntos
		  compose config                   Mostra o arquivo interpretado

		Volumes:
		  volume ls                       Lista os volumes nomeados
		  volume create NOME...            Cria volumes
		  volume rm NOME...                Remove volumes (e os dados) que nenhum container usa
		  volume inspect NOME...           Detalhes em JSON

		A imagem "scratch" e embutida e vazia.

		Exemplos:
		  minidocker build -t backup exemplos\backup
		  minidocker run --rm -v C:\docs:origem:ro -v backups:destino backup
		  minidocker run -d --replicas 3 --name worker -v C:\fila:fila --restart on-failure:3 processador
		  minidocker events --erros
		  cd exemplos & minidocker compose up
		  minidocker run scratch echo ola
		  minidocker run -d --name web --cpus 0.5 scratch ping -t 127.0.0.1
		  minidocker logs -f web
		  minidocker stop web
		  minidocker start web
		""");
    }

    private sealed class LinhaComando
    {
        private readonly List<(string Nome, string Valor)> opcoes = new List<(string Nome, string Valor)>();

        public List<string> Posicionais { get; } = new List<string>();

        public bool Tem(params string[] nomes)
        {
            return opcoes.Any(o => nomes.Contains(o.Nome));
        }

        public string? Valor(params string[] nomes)
        {
            string? encontrado = null;
            foreach (var o in opcoes)
            {
                if (nomes.Contains(o.Nome))
                {
                    encontrado = o.Valor;
                }
            }

            return encontrado;
        }

        public IEnumerable<string> Valores(params string[] nomes)
        {
            return opcoes.Where(o => nomes.Contains(o.Nome)).Select(o => o.Valor);
        }

        public static LinhaComando Analisar(
            IEnumerable<string> argumentos, string[] semValor, string[] comValor, bool pararNoPosicional = false)
        {
            var linha = new LinhaComando();
            var lista = argumentos.ToList();

            for (var i = 0; i < lista.Count; i++)
            {
                var argumento = lista[i];
                if (argumento.Length < 2 || argumento[0] != '-')
                {
                    if (pararNoPosicional)
                    {
                        linha.Posicionais.AddRange(lista.Skip(i));
                        break;
                    }

                    linha.Posicionais.Add(argumento);
                    continue;
                }

                var igual = argumento.IndexOf('=');
                var nome = igual > 0 ? argumento.Substring(0, igual) : argumento;

                if (comValor.Contains(nome))
                {
                    string valor;
                    if (igual > 0)
                    {
                        valor = argumento.Substring(igual + 1);
                    }
                    else if (i + 1 < lista.Count)
                    {
                        valor = lista[++i];
                    }
                    else
                    {
                        throw new ArgumentException("A opcao " + nome + " precisa de um valor.");
                    }

                    linha.opcoes.Add((nome, valor));
                }
                else if (semValor.Contains(argumento))
                {
                    linha.opcoes.Add((argumento, string.Empty));
                }
                else if (argumento[1] != '-' && argumento.Skip(1).All(letra => semValor.Contains("-" + letra)))
                {
                    foreach (var letra in argumento.Skip(1))
                    {
                        linha.opcoes.Add(("-" + letra, string.Empty));
                    }
                }
                else
                {
                    throw new ArgumentException("Opcao desconhecida: '" + argumento + "'.");
                }
            }

            return linha;
        }
    }
}
