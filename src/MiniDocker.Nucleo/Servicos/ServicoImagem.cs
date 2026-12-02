using System.IO.Compression;
using System.Text.Json;
using MiniDocker.Nucleo.Interop;
using MiniDocker.Nucleo.Modelos;
using MiniDocker.Nucleo.Repositorios;

namespace MiniDocker.Nucleo.Servicos;

public class ServicoImagem : IServicoImagem
{
    private const string EntradaMetadados = "imagem.json";
    private const string PastaRootFs = "rootfs";

    private readonly IRepositorioImagem repositorio;
    private readonly string raizImagens;

    public ServicoImagem(string? raizWorkspace = null)
        : this(new RepositorioImagemArquivo(raizWorkspace), raizWorkspace)
    {
    }

    public ServicoImagem(IRepositorioImagem repositorio, string? raizWorkspace = null)
    {
        this.repositorio = repositorio;
        raizImagens = Path.Combine(Workspace.Raiz(raizWorkspace), "images");
        Directory.CreateDirectory(raizImagens);
    }

    public Imagem Construir(
        string contexto,
        string referencia,
        string? arquivo = null,
        Action<string>? saida = null,
        string? comando = null,
        IReadOnlyDictionary<string, string>? ambiente = null)
    {
        var separada = ReferenciaImagem.Separar(referencia);
        contexto = Path.GetFullPath(contexto);
        if (!Directory.Exists(contexto))
        {
            throw new DirectoryNotFoundException("Pasta '" + contexto + "' nao existe.");
        }

        if (saida == null)
        {
            saida = _ => { };
        }

        var miniDockerfile = arquivo ?? Path.Combine(contexto, ArquivoBuild.NomePadrao);
        var instrucoes = new List<InstrucaoBuild>();

        if (arquivo == null && !File.Exists(miniDockerfile))
        {
            saida("Sem MiniDockerfile: a pasta inteira vira a imagem.");
            instrucoes.AddRange(ArquivoBuild.Implicito(contexto, comando == null));
        }
        else
        {
            instrucoes.AddRange(ArquivoBuild.Ler(miniDockerfile));
        }

        // --cmd e -e sobrescrevem o que o MiniDockerfile ou a pasta definirem.
        if (ambiente != null)
        {
            foreach (var par in ambiente)
            {
                instrucoes.Add(new InstrucaoBuild("ENV", par.Key + "=" + par.Value, 0));
            }
        }

        if (!string.IsNullOrWhiteSpace(comando))
        {
            instrucoes.Add(new InstrucaoBuild("CMD", comando, 0));
        }

        var imagem = new Imagem { Repositorio = separada.Repositorio, Tag = separada.Tag };
        var diretorioTemporario = Path.Combine(raizImagens, ".build-" + Guid.NewGuid().ToString("N"));
        var rootfs = Path.Combine(diretorioTemporario, PastaRootFs);
        Directory.CreateDirectory(rootfs);

        try
        {
            for (var passo = 0; passo < instrucoes.Count; passo++)
            {
                var instrucao = instrucoes[passo];
                saida("Passo " + (passo + 1) + "/" + instrucoes.Count + " : " + instrucao);
                AplicarInstrucao(instrucao, imagem, contexto, rootfs, saida);
            }

            return Registrar(imagem, diretorioTemporario);
        }
        catch
        {
            Workspace.ApagarDiretorio(diretorioTemporario);
            throw;
        }
    }

    public IReadOnlyList<Imagem> Listar()
    {
        return repositorio.ObterTodas().OrderByDescending(i => i.CriadaEm).ToList();
    }

    public Imagem Obter(string referenciaOuId)
    {
        if (referenciaOuId == Imagem.NomeScratch || referenciaOuId == Imagem.NomeScratch + ":latest")
        {
            return Imagem.Scratch;
        }

        var referencia = TentarNormalizar(referenciaOuId);
        if (referencia != null)
        {
            var porReferencia = repositorio.ObterPorReferencia(referencia);
            if (porReferencia != null)
            {
                return porReferencia;
            }
        }

        var porId = repositorio.ObterTodas()
            .Where(i => i.Id.StartsWith(referenciaOuId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (porId.Count == 1)
        {
            return porId[0];
        }

        if (porId.Count == 0)
        {
            throw new InvalidOperationException(
                "Imagem '" + referenciaOuId + "' nao existe. Use 'minidocker build' ou 'minidocker load'.");
        }

        throw new InvalidOperationException("O prefixo '" + referenciaOuId + "' corresponde a mais de uma imagem.");
    }

    public void Remover(string referenciaOuId)
    {
        var imagem = Obter(referenciaOuId);
        if (imagem.EhScratch)
        {
            throw new InvalidOperationException("A imagem scratch e embutida e nao pode ser removida.");
        }

        repositorio.Remover(imagem.Id);
        Workspace.ApagarDiretorio(Path.Combine(raizImagens, imagem.Id));
    }

    public Imagem Commit(Conteiner conteiner, string referencia)
    {
        var separada = ReferenciaImagem.Separar(referencia);
        var origem = conteiner.Imagem == Imagem.NomeScratch ? null : TentarObter(conteiner.Imagem);

        var historico = new List<string>();
        if (origem != null)
        {
            historico.AddRange(origem.Historico);
        }
        historico.Add("COMMIT do container " + conteiner.Nome);

        var imagem = new Imagem
        {
            Repositorio = separada.Repositorio,
            Tag = separada.Tag,
            Comando = conteiner.Comando,
            Ambiente = new Dictionary<string, string>(conteiner.Ambiente),
            Historico = historico
        };

        var diretorioTemporario = Path.Combine(raizImagens, ".commit-" + Guid.NewGuid().ToString("N"));
        try
        {
            Workspace.CopiarDiretorio(conteiner.CaminhoRootFs, Path.Combine(diretorioTemporario, PastaRootFs));
            return Registrar(imagem, diretorioTemporario);
        }
        catch
        {
            Workspace.ApagarDiretorio(diretorioTemporario);
            throw;
        }
    }

    public void Exportar(string referenciaOuId, string arquivoZip)
    {
        var imagem = Obter(referenciaOuId);
        if (imagem.EhScratch)
        {
            throw new InvalidOperationException("A imagem scratch e embutida e nao precisa ser exportada.");
        }

        if (File.Exists(arquivoZip))
        {
            File.Delete(arquivoZip);
        }

        using (var zip = ZipFile.Open(arquivoZip, ZipArchiveMode.Create))
        {
            var metadados = zip.CreateEntry(EntradaMetadados);
            using (var fluxo = metadados.Open())
            {
                JsonSerializer.Serialize(fluxo, imagem, new JsonSerializerOptions { WriteIndented = true });
            }

            foreach (var diretorio in Directory.EnumerateDirectories(imagem.CaminhoRootFs, "*", SearchOption.AllDirectories))
            {
                zip.CreateEntry(NomeEntrada(imagem.CaminhoRootFs, diretorio) + "/");
            }

            foreach (var arquivo in Directory.EnumerateFiles(imagem.CaminhoRootFs, "*", SearchOption.AllDirectories))
            {
                zip.CreateEntryFromFile(arquivo, NomeEntrada(imagem.CaminhoRootFs, arquivo));
            }
        }
    }

    public Imagem Importar(string arquivoZip)
    {
        var diretorioTemporario = Path.Combine(raizImagens, ".load-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(arquivoZip, diretorioTemporario);

            var caminhoMetadados = Path.Combine(diretorioTemporario, EntradaMetadados);
            if (!File.Exists(caminhoMetadados))
            {
                throw new InvalidOperationException("'" + arquivoZip + "' nao e uma imagem do MiniDocker.");
            }

            var imagem = JsonSerializer.Deserialize<Imagem>(File.ReadAllText(caminhoMetadados));
            if (imagem == null)
            {
                throw new InvalidOperationException("Metadados da imagem vazios.");
            }

            File.Delete(caminhoMetadados);
            ReferenciaImagem.Separar(imagem.Referencia);
            Directory.CreateDirectory(Path.Combine(diretorioTemporario, PastaRootFs));

            return Registrar(imagem, diretorioTemporario);
        }
        catch
        {
            Workspace.ApagarDiretorio(diretorioTemporario);
            throw;
        }
    }

    private void AplicarInstrucao(
        InstrucaoBuild instrucao, Imagem imagem, string contexto, string rootfs, Action<string> saida)
    {
        switch (instrucao.Nome)
        {
            case "FROM":
                var baseImagem = Obter(instrucao.Argumentos);
                if (!baseImagem.EhScratch)
                {
                    Workspace.CopiarDiretorio(baseImagem.CaminhoRootFs, rootfs);
                    imagem.Comando = baseImagem.Comando;
                    imagem.Ambiente = new Dictionary<string, string>(baseImagem.Ambiente);
                    imagem.Historico.AddRange(baseImagem.Historico);
                }
                break;

            case "COPY":
                var copia = ArquivoBuild.SepararCopy(instrucao.Argumentos);
                var ehDir = copia.Destino.EndsWith('/') || copia.Destino.EndsWith('\\');
                Copiar(
                    Workspace.CaminhoDentro(contexto, copia.Origem),
                    Workspace.CaminhoDentro(rootfs, copia.Destino),
                    ehDir);
                break;

            case "ENV":
                var env = ArquivoBuild.SepararEnv(instrucao.Argumentos);
                imagem.Ambiente[env.Chave] = env.Valor;
                break;

            case "CMD":
                imagem.Comando = instrucao.Argumentos;
                break;

            case "RUN":
                ExecutarPassoRun(instrucao, imagem, rootfs, saida);
                break;
        }

        imagem.Historico.Add(instrucao.ToString());
    }

    // Executa o RUN dentro de um Job Object isolado e confinado ao rootfs em construcao.
    private static void ExecutarPassoRun(InstrucaoBuild instrucao, Imagem imagem, string rootfs, Action<string> saida)
    {
        IntegridadeBaixa.RotularPasta(rootfs);
        using (var trabalho = new ObjetoTrabalho(LimitesRecursos.Nenhum, @"Local\MiniDocker-build-" + Guid.NewGuid().ToString("N")))
        {
            var resultado = ExecutorProcesso.Executar(
                trabalho, instrucao.Argumentos, rootfs, imagem.Ambiente,
                linha => saida(" ---> " + linha),
                true);

            if (resultado.CodigoSaida != 0)
            {
                throw new InvalidOperationException(
                    "Linha " + instrucao.Linha + ": '" + instrucao + "' terminou com codigo " + resultado.CodigoSaida + ".");
            }
        }
    }

    private static void Copiar(string origem, string destino, bool destinoEhDiretorio)
    {
        if (Directory.Exists(origem))
        {
            var relativo = Path.GetRelativePath(origem, destino);
            if (!relativo.StartsWith("..") && !Path.IsPathRooted(relativo))
            {
                throw new InvalidOperationException(
                    "COPY: '" + origem + "' contem a pasta do MiniDocker; copiar seria copiar a si mesmo. Use uma pasta so com os arquivos da imagem.");
            }

            Workspace.CopiarDiretorio(origem, destino);
            return;
        }

        if (!File.Exists(origem))
        {
            throw new FileNotFoundException("COPY: '" + origem + "' nao existe no contexto de build.");
        }

        if (destinoEhDiretorio || Directory.Exists(destino))
        {
            destino = Path.Combine(destino, Path.GetFileName(origem));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.Copy(origem, destino, true);
    }

    private Imagem Registrar(Imagem imagem, string diretorioPreparado)
    {
        var destino = Path.Combine(raizImagens, imagem.Id);
        Workspace.ApagarDiretorio(destino);
        Directory.Move(diretorioPreparado, destino);

        imagem.CaminhoRootFs = Path.Combine(destino, PastaRootFs);
        imagem.TamanhoBytes = Workspace.TamanhoDiretorio(imagem.CaminhoRootFs);

        var substituida = repositorio.Salvar(imagem);
        if (substituida != null)
        {
            Workspace.ApagarDiretorio(Path.Combine(raizImagens, substituida.Id));
        }

        return imagem;
    }

    private Imagem? TentarObter(string referenciaOuId)
    {
        try
        {
            return Obter(referenciaOuId);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? TentarNormalizar(string referencia)
    {
        try
        {
            return ReferenciaImagem.Normalizar(referencia);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string NomeEntrada(string raiz, string caminho)
    {
        return PastaRootFs + "/" + Path.GetRelativePath(raiz, caminho).Replace('\\', '/');
    }
}
