using System.Text.RegularExpressions;
using MiniDocker.Nucleo.Interop;
using MiniDocker.Nucleo.Modelos;
using MiniDocker.Nucleo.Rede;
using MiniDocker.Nucleo.Repositorios;

namespace MiniDocker.Nucleo.Servicos;

public class ServicoConteiner : IServicoConteiner
{
    public const int CodigoSaidaParado = 137;

    private static readonly TimeSpan EsperaMaximaParada = TimeSpan.FromSeconds(10);
    private static readonly Regex PadraoNome = new Regex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,62}$", RegexOptions.Compiled);

    private readonly IRepositorioConteiner repositorio;
    private readonly IServicoImagem imagens;
    private readonly ServicoVolume volumes;
    private readonly RegistroEventos eventos;
    private readonly string raizWorkspace;

    public ServicoConteiner(string? raizWorkspace = null)
        : this(new RepositorioConteinerArquivo(raizWorkspace), new ServicoImagem(raizWorkspace), raizWorkspace)
    {
    }

    public ServicoConteiner(IRepositorioConteiner repositorio, IServicoImagem imagens, string? raizWorkspace = null)
    {
        this.repositorio = repositorio;
        this.imagens = imagens;
        volumes = new ServicoVolume(raizWorkspace, repositorio);
        eventos = new RegistroEventos(raizWorkspace);
        this.raizWorkspace = Workspace.Raiz(raizWorkspace);
        Directory.CreateDirectory(Path.Combine(this.raizWorkspace, "containers"));
        Directory.CreateDirectory(Path.Combine(this.raizWorkspace, "logs"));
    }

    public Conteiner Criar(string? nome, string imagem, string? comando = null, OpcoesConteiner? opcoes = null)
    {
        if (opcoes == null)
        {
            opcoes = OpcoesConteiner.Padrao;
        }

        if (nome == null)
        {
            nome = GerarNome();
        }

        ValidarNome(nome);
        opcoes.Limites.Validar();
        var origem = imagens.Obter(imagem);

        if (string.IsNullOrWhiteSpace(comando))
        {
            comando = origem.Comando;
        }

        if (string.IsNullOrWhiteSpace(comando))
        {
            throw new ArgumentException(
                "Nenhum comando informado e a imagem '" + origem.Referencia + "' nao define CMD.", nameof(comando));
        }

        if (repositorio.ObterPorNome(nome) != null)
        {
            throw new InvalidOperationException("Ja existe um container com o nome '" + nome + "'.");
        }

        var especificacoes = new List<(string Origem, string Destino, bool SomenteLeitura)>();
        foreach (var vol in opcoes.Volumes)
        {
            var esp = EspecificacaoVolume.Separar(vol);
            if (EspecificacaoVolume.EhNomeado(esp.Origem))
            {
                EspecificacaoVolume.ValidarNome(esp.Origem);
            }

            especificacoes.Add(esp);
        }

        if (opcoes.RemoverAoFinalizar && opcoes.Reinicio.Modo != ModoReinicio.Nao)
        {
            throw new ArgumentException("--rm e --restart nao podem ser usados juntos.");
        }

        var portas = new List<MapeamentoPorta>();
        foreach (var p in opcoes.Portas)
        {
            portas.Add(MapeamentoPorta.Interpretar(p));
        }

        if (portas.GroupBy(p => p.PortaContainer).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("A mesma porta do container foi publicada mais de uma vez.");
        }

        if (portas.Where(p => !p.Aleatoria).GroupBy(p => p.PortaHost).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("A mesma porta do host foi usada mais de uma vez.");
        }

        if (opcoes.Privilegiado && especificacoes.Any(e => e.SomenteLeitura))
        {
            throw new ArgumentException("Volumes :ro exigem o container confinado; nao use --privileged junto.");
        }

        var caminhoRootFs = Path.Combine(raizWorkspace, "containers", nome);
        Workspace.ApagarDiretorio(caminhoRootFs);
        var montagens = new List<Montagem>();

        try
        {
            if (origem.EhScratch)
            {
                Directory.CreateDirectory(caminhoRootFs);
            }
            else
            {
                Workspace.CopiarDiretorio(origem.CaminhoRootFs, caminhoRootFs);
            }

            foreach (var e in especificacoes)
            {
                var montada = Montar(caminhoRootFs, e.Origem, e.Destino);
                montagens.Add(new Montagem
                {
                    Origem = montada.Origem,
                    Destino = montada.Destino,
                    NomeVolume = montada.NomeVolume,
                    SomenteLeitura = e.SomenteLeitura
                });
            }
        }
        catch
        {
            Workspace.ApagarDiretorio(caminhoRootFs);
            throw;
        }

        var ambiente = new Dictionary<string, string>(origem.Ambiente);
        foreach (var par in opcoes.Ambiente)
        {
            ambiente[par.Key] = par.Value;
        }

        var conteiner = new Conteiner
        {
            Nome = nome,
            Imagem = origem.Referencia,
            Comando = comando,
            Ambiente = ambiente,
            CaminhoRootFs = caminhoRootFs,
            Limites = opcoes.Limites,
            RemoverAoFinalizar = opcoes.RemoverAoFinalizar,
            Volumes = montagens,
            Privilegiado = opcoes.Privilegiado,
            Reinicio = opcoes.Reinicio,
            Grupo = opcoes.Grupo,
            Projeto = opcoes.Projeto,
            Portas = portas
        };

        repositorio.Salvar(conteiner);
        eventos.Registrar(nome, TiposEvento.Criado, "imagem " + origem.Referencia);
        return conteiner;
    }

    public IReadOnlyList<Conteiner> ListarGrupo(string grupo)
    {
        return repositorio.ObterTodos()
            .Where(c => c.Grupo == grupo)
            .OrderBy(c => IndiceReplica(c.Nome))
            .ToList();
    }

    public IReadOnlyList<Conteiner> Escalar(string grupo, int quantidade)
    {
        if (quantidade < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantidade), "A quantidade de replicas nao pode ser negativa.");
        }

        var membros = ListarGrupo(grupo);
        if (membros.Count == 0)
        {
            throw new InvalidOperationException(
                "Nao ha replicas do grupo '" + grupo + "'. Crie com: minidocker run -d --replicas N --name " + grupo + " IMAGEM");
        }

        var modelo = membros[0];
        ValidarPortasDoGrupo(modelo.Portas, quantidade);

        var excedentes = membros.Skip(quantidade).Reverse().ToList();
        foreach (var excedente in excedentes)
        {
            Remover(excedente.Nome, true);
        }

        var volumesLista = new List<string>();
        foreach (var v in modelo.Volumes)
        {
            volumesLista.Add(EspecificarDeNovo(v));
        }

        var portasLista = new List<string>();
        foreach (var p in modelo.Portas)
        {
            portasLista.Add(p.Ip + ":" + p.PortaHost + ":" + p.PortaContainer);
        }

        var opcoes = new OpcoesConteiner
        {
            Ambiente = modelo.Ambiente,
            Limites = modelo.Limites,
            Volumes = volumesLista,
            Privilegiado = modelo.Privilegiado,
            Reinicio = modelo.Reinicio,
            Grupo = grupo,
            Projeto = modelo.Projeto,
            Portas = portasLista
        };

        var novas = new List<Conteiner>();
        var proximo = membros.Max(c => IndiceReplica(c.Nome)) + 1;
        for (var restantes = quantidade - membros.Count; restantes > 0; restantes--)
        {
            novas.Add(Criar(NomeReplica(grupo, proximo), modelo.Imagem, modelo.Comando, opcoes));
            proximo++;
        }

        return novas;
    }

    public static string NomeReplica(string grupo, int indice)
    {
        return grupo + "-" + indice;
    }

    public static void ValidarPortasDoGrupo(IEnumerable<MapeamentoPorta> portas, int quantidade)
    {
        if (quantidade <= 1)
        {
            return;
        }

        foreach (var porta in portas)
        {
            if (!porta.Aleatoria)
            {
                throw new ArgumentException(
                    "O grupo publica a porta fixa " + porta.PortaHost + ", que so uma replica pode ocupar. " +
                    "Para varias replicas, publique com porta sorteada: -p " + porta.PortaContainer);
            }
        }
    }

    private static int IndiceReplica(string nome)
    {
        var traco = nome.LastIndexOf('-');
        if (traco >= 0 && int.TryParse(nome.Substring(traco + 1), out var indice))
        {
            return indice;
        }

        return 0;
    }

    private static string EspecificarDeNovo(Montagem montagem)
    {
        var origem = montagem.NomeVolume ?? montagem.Origem;
        var sufixo = montagem.SomenteLeitura ? ":ro" : "";
        return origem + ":" + montagem.Destino + sufixo;
    }

    private Montagem Montar(string caminhoRootFs, string origem, string destino)
    {
        var nomeado = EspecificacaoVolume.EhNomeado(origem);
        var pastaOrigem = nomeado ? volumes.Criar(origem) : Path.GetFullPath(origem);
        Directory.CreateDirectory(pastaOrigem);

        var pontoMontagem = Workspace.CaminhoDentro(caminhoRootFs, destino);
        if (Path.GetRelativePath(caminhoRootFs, pontoMontagem) == ".")
        {
            throw new ArgumentException("Um volume nao pode ser montado na raiz do container.");
        }

        if (File.Exists(pontoMontagem) || Workspace.EhLink(pontoMontagem))
        {
            throw new ArgumentException("O destino '" + destino + "' ja e um arquivo ou outro volume no container.");
        }

        if (Directory.Exists(pontoMontagem))
        {
            if (nomeado && Workspace.DiretorioVazio(pastaOrigem))
            {
                Workspace.CopiarDiretorio(pontoMontagem, pastaOrigem);
            }

            Workspace.ApagarDiretorio(pontoMontagem);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(pontoMontagem)!);
        Workspace.CriarJuncao(pontoMontagem, pastaOrigem);

        return new Montagem
        {
            Origem = pastaOrigem,
            Destino = Path.GetRelativePath(caminhoRootFs, pontoMontagem),
            NomeVolume = nomeado ? origem : null
        };
    }

    public static void VerificarConflitoDeVolumes(Conteiner conteiner, IEnumerable<Conteiner> rodando)
    {
        if (conteiner.Privilegiado)
        {
            return;
        }

        foreach (var outro in rodando)
        {
            if (outro.Privilegiado || outro.Nome == conteiner.Nome)
            {
                continue;
            }

            foreach (var meu in conteiner.Volumes)
            {
                foreach (var dele in outro.Volumes)
                {
                    if (dele.SomenteLeitura != meu.SomenteLeitura && Sobrepoe(dele.Origem, meu.Origem))
                    {
                        var modo = dele.SomenteLeitura ? "so leitura" : "gravavel";
                        throw new InvalidOperationException(
                            "A pasta '" + meu.Origem + "' esta montada " + modo + " " +
                            "no container '" + outro.Nome + "'. O :ro e um rotulo de integridade na propria pasta, entao " +
                            "ela nao pode ser so leitura num container e gravavel em outro ao mesmo tempo. Monte do mesmo jeito nos dois.");
                    }
                }
            }
        }
    }

    private static bool Sobrepoe(string a, string b)
    {
        var comparacao = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)) + Path.DirectorySeparatorChar;
        b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)) + Path.DirectorySeparatorChar;
        return a.StartsWith(b, comparacao) || b.StartsWith(a, comparacao);
    }

    private static void PrepararConfinamento(Conteiner conteiner)
    {
        if (conteiner.Privilegiado)
        {
            return;
        }

        IntegridadeBaixa.RotularPasta(conteiner.CaminhoRootFs);
        foreach (var volume in conteiner.Volumes)
        {
            IntegridadeBaixa.RotularPasta(volume.Origem, volume.SomenteLeitura);
        }
    }

    public Conteiner Iniciar(string nomeOuId, Action<string>? saida = null, bool interativo = false)
    {
        var conteiner = Obter(nomeOuId);
        if (conteiner.Estado == EstadoConteiner.Executando)
        {
            throw new InvalidOperationException("O container '" + conteiner.Nome + "' ja esta em execucao.");
        }

        int? codigoSaida = null;
        ContabilidadeTrabalho? contabilidade = null;
        string? erroKernel = null;
        var travaErro = new object();
        var reinicios = 0;
        var nome = conteiner.Nome;

        IntegridadeBaixa.ExigirWindows();
        VerificarConflitoDeVolumes(conteiner, Listar().Where(c => c.Estado == EstadoConteiner.Executando));
        PrepararConfinamento(conteiner);

        using (var rede = RedeConteiner.Abrir(conteiner.Portas))
        using (var trabalho = new ObjetoTrabalho(conteiner.Limites, conteiner.NomeTrabalho))
        using (var log = interativo ? null : AbrirLog(conteiner))
        {
            var travaLog = new object();

            Action<string> escrever = linha =>
            {
                lock (travaLog)
                {
                    if (log != null)
                    {
                        log.WriteLine(LinhaLog.Formatar(DateTime.UtcNow, linha));
                    }
                }

                if (saida != null)
                {
                    saida(linha);
                }
            };

            var monitor = trabalho.MonitorarEventos(evento =>
            {
                if (!evento.EhErro)
                {
                    return;
                }

                lock (travaErro)
                {
                    erroKernel = evento.Descricao;
                }

                eventos.Registrar(nome, TiposEvento.Erro, evento.Descricao);
                escrever("[minidocker] kernel: " + evento.Descricao);
            });

            conteiner = repositorio.Atualizar(nome, c =>
            {
                c.Estado = EstadoConteiner.Executando;
                c.IniciadoEm = DateTime.UtcNow;
                c.FinalizadoEm = null;
                c.CodigoSaida = null;
                c.IdProcesso = null;
                c.ParadaSolicitada = false;
                c.Reinicios = 0;
                c.MotivoTermino = null;
                c.Portas = rede.Mapeamentos.ToList();
            });

            var detalheInicio = rede.Mapeamentos.Count == 0
                ? conteiner.Comando
                : conteiner.Comando + " (portas " + string.Join(", ", rede.Mapeamentos.Select(p => p.Descrever())) + ")";
            eventos.Registrar(nome, TiposEvento.Iniciado, detalheInicio);

            foreach (var porta in rede.Mapeamentos)
            {
                escrever("[minidocker] rede: " + porta.Descrever() +
                    " (o programa escuta em 127.0.0.1:" + porta.PortaInterna + ", variavel PORT_" + porta.PortaContainer + ")");
            }

            try
            {
                Action<string>? encaminhar = log == null ? null : escrever;

                while (true)
                {
                    lock (travaErro)
                    {
                        erroKernel = null;
                    }

                    var resultado = ExecutorProcesso.Executar(
                        trabalho, conteiner.Comando, conteiner.CaminhoRootFs, AmbienteDoProcesso(conteiner, rede),
                        encaminhar, !conteiner.Privilegiado,
                        pid => repositorio.Atualizar(nome, c => c.IdProcesso = pid));

                    codigoSaida = resultado.CodigoSaida;
                    contabilidade = resultado.Contabilidade;

                    if (ParadaSolicitada(nome) || !conteiner.Reinicio.DeveReiniciar(resultado.CodigoSaida, reinicios))
                    {
                        break;
                    }

                    var espera = PoliticaReinicio.Espera(reinicios);
                    reinicios++;

                    string? erroAtual;
                    lock (travaErro)
                    {
                        erroAtual = erroKernel;
                    }

                    var motivo = DescreverTermino(resultado.CodigoSaida, erroAtual, false)
                        ?? ("codigo " + resultado.CodigoSaida);
                    var tentativa = reinicios;

                    escrever(string.Format("[minidocker] processo terminou ({0}); reiniciando em {1:0} s (reinicio {2})",
                        motivo, espera.TotalSeconds, tentativa));
                    eventos.Registrar(nome, TiposEvento.Reiniciando, "reinicio " + tentativa + " apos " + motivo);

                    repositorio.Atualizar(nome, c =>
                    {
                        c.Reinicios = tentativa;
                        c.MotivoTermino = motivo;
                    });

                    if (AguardarOuParar(nome, espera))
                    {
                        break;
                    }
                }
            }
            catch (Exception excecao)
            {
                escrever("[minidocker] erro ao executar: " + excecao.Message);
                throw;
            }
            finally
            {
                monitor.Dispose();

                string? erroFinal;
                lock (travaErro)
                {
                    erroFinal = erroKernel;
                }

                conteiner = repositorio.Atualizar(nome, c =>
                {
                    c.Estado = c.ParadaSolicitada ? EstadoConteiner.Parado : EstadoConteiner.Finalizado;
                    c.FinalizadoEm = DateTime.UtcNow;
                    c.CodigoSaida = c.ParadaSolicitada ? CodigoSaidaParado : codigoSaida;
                    c.MotivoTermino = DescreverTermino(codigoSaida, erroFinal, c.ParadaSolicitada);
                    if (contabilidade != null)
                    {
                        c.MemoriaUsadaBytes = contabilidade.PicoMemoriaBytes;
                        c.TempoCpuMs = contabilidade.TempoCpuMs;
                        c.TotalProcessos = contabilidade.TotalProcessos;
                        c.FalhasDePagina = contabilidade.FalhasDePagina;
                    }
                });

                RegistrarFim(conteiner);
            }
        }

        if (conteiner.RemoverAoFinalizar)
        {
            Remover(conteiner.Nome);
        }

        return conteiner;
    }

    private void RegistrarFim(Conteiner conteiner)
    {
        var codigo = CodigosSaida.Descrever(conteiner.CodigoSaida);
        string tipo;
        string detalhe;

        if (conteiner.Estado == EstadoConteiner.Parado)
        {
            tipo = TiposEvento.Parado;
            detalhe = codigo;
        }
        else if (conteiner.CodigoSaida == 0 && conteiner.MotivoTermino == null)
        {
            tipo = TiposEvento.Terminou;
            detalhe = codigo;
        }
        else
        {
            tipo = TiposEvento.Falhou;
            detalhe = conteiner.MotivoTermino ?? codigo;
        }

        eventos.Registrar(conteiner.Nome, tipo, detalhe);
    }

    public static string? DescreverTermino(int? codigo, string? erroKernel, bool parado)
    {
        if (parado)
        {
            return "parado pelo usuario (stop)";
        }

        if (erroKernel != null)
        {
            return erroKernel;
        }

        if (!codigo.HasValue)
        {
            return "falha ao executar";
        }

        if (codigo.Value == 0)
        {
            return null;
        }

        if (CodigosSaida.EhFalha(codigo.Value))
        {
            return "falha: " + CodigosSaida.Descrever(codigo.Value);
        }

        return "terminou com erro (codigo " + codigo.Value + ")";
    }

    private static Dictionary<string, string> AmbienteDoProcesso(Conteiner conteiner, RedeConteiner? rede = null)
    {
        var ambiente = new Dictionary<string, string>(conteiner.Ambiente);
        ambiente.TryAdd("HOSTNAME", conteiner.Nome);

        var origemPortas = rede != null ? rede.Mapeamentos : conteiner.Portas;
        var portas = new List<MapeamentoPorta>();
        foreach (var p in origemPortas)
        {
            if (p.PortaInterna.HasValue)
            {
                portas.Add(p);
            }
        }

        foreach (var porta in portas)
        {
            ambiente["PORT_" + porta.PortaContainer] = porta.PortaInterna!.Value.ToString();
        }

        if (portas.Count > 0)
        {
            ambiente["PORT"] = portas[0].PortaInterna!.Value.ToString();
        }

        return ambiente;
    }

    private bool ParadaSolicitada(string nome)
    {
        var conteiner = repositorio.ObterPorNome(nome);
        return conteiner == null || conteiner.ParadaSolicitada;
    }

    private bool AguardarOuParar(string nome, TimeSpan espera)
    {
        var limite = DateTime.UtcNow + espera;
        while (DateTime.UtcNow < limite)
        {
            if (ParadaSolicitada(nome))
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return ParadaSolicitada(nome);
    }

    public Conteiner Executar(string? nome, string imagem, string? comando = null,
        OpcoesConteiner? opcoes = null, Action<string>? saida = null)
    {
        var conteiner = Criar(nome, imagem, comando, opcoes);
        return Iniciar(conteiner.Nome, saida);
    }

    public Conteiner Obter(string nomeOuId)
    {
        var todos = repositorio.ObterTodos();
        var conteiner = todos.FirstOrDefault(c => c.Nome == nomeOuId);

        if (conteiner == null)
        {
            var porId = todos
                .Where(c => c.Id.StartsWith(nomeOuId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (porId.Count == 1)
            {
                conteiner = porId[0];
            }
            else if (porId.Count == 0)
            {
                throw new InvalidOperationException("Container '" + nomeOuId + "' nao existe.");
            }
            else
            {
                throw new InvalidOperationException("O prefixo '" + nomeOuId + "' corresponde a mais de um container.");
            }
        }

        return Reconciliar(conteiner);
    }

    public IReadOnlyList<Conteiner> Listar()
    {
        var resultado = new List<Conteiner>();
        foreach (var c in repositorio.ObterTodos())
        {
            resultado.Add(Reconciliar(c));
        }

        return resultado;
    }

    public Conteiner Parar(string nomeOuId)
    {
        var conteiner = Obter(nomeOuId);
        if (conteiner.Estado != EstadoConteiner.Executando)
        {
            throw new InvalidOperationException("O container '" + conteiner.Nome + "' nao esta em execucao.");
        }

        // Marca parada antes de encerrar para distinguir stop de termino normal.
        repositorio.Atualizar(conteiner.Nome, c => c.ParadaSolicitada = true);

        using (var trabalho = ObjetoTrabalho.Abrir(conteiner.NomeTrabalho))
        {
            if (trabalho != null)
            {
                trabalho.Encerrar(CodigoSaidaParado);
            }
        }

        var limite = DateTime.UtcNow + EsperaMaximaParada;
        while (DateTime.UtcNow < limite)
        {
            var atual = repositorio.ObterPorNome(conteiner.Nome);
            if (atual == null)
            {
                conteiner.Estado = EstadoConteiner.Parado;
                conteiner.CodigoSaida = CodigoSaidaParado;
                return conteiner;
            }

            conteiner = Reconciliar(atual);
            if (conteiner.Estado != EstadoConteiner.Executando)
            {
                return conteiner;
            }

            Thread.Sleep(50);
        }

        throw new TimeoutException("O container '" + conteiner.Nome + "' nao terminou a tempo.");
    }

    public void Remover(string nomeOuId, bool forcar = false)
    {
        var conteiner = Obter(nomeOuId);

        if (conteiner.Estado == EstadoConteiner.Executando)
        {
            if (!forcar)
            {
                throw new InvalidOperationException(
                    "O container '" + conteiner.Nome + "' esta em execucao. Pare-o antes ou use rm -f.");
            }

            repositorio.Atualizar(conteiner.Nome, c => c.RemoverAoFinalizar = false);
            Parar(conteiner.Nome);
        }

        repositorio.Remover(conteiner.Nome);
        Workspace.ApagarDiretorio(conteiner.CaminhoRootFs);
        File.Delete(CaminhoLog(conteiner));
        eventos.Registrar(conteiner.Nome, TiposEvento.Removido);
    }

    public int ExecutarNoConteiner(string nomeOuId, string comando)
    {
        var conteiner = Obter(nomeOuId);
        if (string.IsNullOrWhiteSpace(comando))
        {
            throw new ArgumentException("O comando nao pode ser vazio.", nameof(comando));
        }

        using (var trabalho = AbrirTrabalho(conteiner))
        {
            return ExecutorProcesso.ExecutarAnexado(
                trabalho, comando, conteiner.CaminhoRootFs, AmbienteDoProcesso(conteiner), !conteiner.Privilegiado);
        }
    }

    public ContabilidadeTrabalho Estatisticas(string nomeOuId)
    {
        var conteiner = Obter(nomeOuId);
        using (var trabalho = AbrirTrabalho(conteiner))
        {
            return trabalho.Contabilizar();
        }
    }

    public void LerLogs(string nomeOuId, bool seguir, Action<string> saida, CancellationToken cancelamento = default)
    {
        LerLogs(new[] { nomeOuId }, seguir, linha => saida(linha.Texto), cancelamento);
    }

    public void LerLogs(IReadOnlyList<string> nomesOuIds, bool seguir, Action<LinhaLog> saida,
        CancellationToken cancelamento = default)
    {
        var conteineres = new List<Conteiner>();
        var leitores = new List<LeitorLog>();
        foreach (var id in nomesOuIds)
        {
            var c = Obter(id);
            conteineres.Add(c);
            leitores.Add(new LeitorLog(c.Nome, CaminhoLog(c)));
        }

        try
        {
            while (true)
            {
                var rodando = seguir && conteineres.Any(EstaRodando);

                var novasLinhas = leitores
                    .SelectMany(l => l.LerNovas())
                    .OrderBy(l => l.Momento ?? DateTime.MinValue);

                foreach (var linha in novasLinhas)
                {
                    saida(linha);
                }

                if (!rodando || cancelamento.WaitHandle.WaitOne(200))
                {
                    return;
                }
            }
        }
        finally
        {
            foreach (var leitor in leitores)
            {
                leitor.Dispose();
            }
        }
    }

    private bool EstaRodando(Conteiner conteiner)
    {
        var atual = repositorio.ObterPorNome(conteiner.Nome);
        return atual != null && Reconciliar(atual).Estado == EstadoConteiner.Executando;
    }

    private sealed class LeitorLog : IDisposable
    {
        private readonly string conteiner;
        private readonly string caminho;
        private StreamReader? leitor;

        public LeitorLog(string conteiner, string caminho)
        {
            this.conteiner = conteiner;
            this.caminho = caminho;
        }

        public List<LinhaLog> LerNovas()
        {
            var linhas = new List<LinhaLog>();
            if (leitor == null)
            {
                if (!File.Exists(caminho))
                {
                    return linhas;
                }

                var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                leitor = new StreamReader(fluxo);
            }

            string? texto;
            while ((texto = leitor.ReadLine()) != null)
            {
                linhas.Add(LinhaLog.Interpretar(conteiner, texto));
            }

            return linhas;
        }

        public void Dispose()
        {
            if (leitor != null)
            {
                leitor.Dispose();
            }
        }
    }

    // Corrige registro preso em Executando se o processo dono caiu sem gravar o fim.
    private Conteiner Reconciliar(Conteiner conteiner)
    {
        if (conteiner.Estado != EstadoConteiner.Executando || ObjetoTrabalho.Existe(conteiner.NomeTrabalho))
        {
            return conteiner;
        }

        return repositorio.Atualizar(conteiner.Nome, c =>
        {
            if (c.Estado == EstadoConteiner.Executando)
            {
                c.Estado = c.ParadaSolicitada ? EstadoConteiner.Parado : EstadoConteiner.Finalizado;
                c.FinalizadoEm = DateTime.UtcNow;
            }
        });
    }

    private static ObjetoTrabalho AbrirTrabalho(Conteiner conteiner)
    {
        if (conteiner.Estado == EstadoConteiner.Executando)
        {
            var trabalho = ObjetoTrabalho.Abrir(conteiner.NomeTrabalho);
            if (trabalho != null)
            {
                return trabalho;
            }
        }

        throw new InvalidOperationException("O container '" + conteiner.Nome + "' nao esta em execucao.");
    }

    private StreamWriter AbrirLog(Conteiner conteiner)
    {
        var fluxo = new FileStream(CaminhoLog(conteiner), FileMode.Append, FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete);
        return new StreamWriter(fluxo) { AutoFlush = true };
    }

    private string CaminhoLog(Conteiner conteiner)
    {
        return Path.Combine(raizWorkspace, "logs", conteiner.Id + ".log");
    }

    private static void ValidarNome(string nome)
    {
        if (!PadraoNome.IsMatch(nome))
        {
            throw new ArgumentException(
                "Nome de container invalido: '" + nome + "'. Use letras, digitos, '_', '.' ou '-'.", nameof(nome));
        }
    }

    private string GerarNome()
    {
        string[] adjetivos = { "agil", "bravo", "calmo", "curioso", "esperto", "feliz", "gentil", "sereno", "veloz", "zen" };
        string[] cientistas = { "dijkstra", "hopper", "knuth", "lamport", "liskov", "lovelace", "ritchie", "tanenbaum", "thompson", "turing" };

        for (var tentativa = 0; ; tentativa++)
        {
            var nome = adjetivos[Random.Shared.Next(adjetivos.Length)] + "_" + cientistas[Random.Shared.Next(cientistas.Length)];
            if (tentativa >= 20)
            {
                nome += Random.Shared.Next(100);
            }

            if (repositorio.ObterPorNome(nome) == null)
            {
                return nome;
            }
        }
    }
}
