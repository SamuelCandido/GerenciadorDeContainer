using MiniDocker.Nucleo.Modelos;
using MiniDocker.Nucleo.Servicos;

namespace MiniDocker.Nucleo.Compose;

public sealed class ServicoCompose
{
    private readonly IServicoConteiner conteineres;
    private readonly IServicoImagem imagens;

    public ServicoCompose(IServicoConteiner conteineres, IServicoImagem imagens)
    {
        this.conteineres = conteineres;
        this.imagens = imagens;
    }

    public IReadOnlyList<Conteiner> Subir(DefinicaoCompose compose, Action<string>? saida = null)
    {
        if (saida == null)
        {
            saida = _ => { };
        }

        var resultado = new List<Conteiner>();

        foreach (var servico in compose.Servicos)
        {
            if (servico.Build != null)
            {
                var pasta = servico.Build;
                saida("[" + servico.Nome + "] construindo a imagem " + servico.Imagem + " de " + pasta);
                imagens.Construir(pasta, servico.Imagem, saida: linha => saida("[" + servico.Nome + "]   " + linha));
            }

            var membros = conteineres.ListarGrupo(servico.Nome);
            var estranho = membros.FirstOrDefault(c => c.Projeto != compose.Projeto);
            if (estranho != null)
            {
                throw new InvalidOperationException(
                    "Ja existe o container '" + estranho.Nome + "' fora do projeto '" + compose.Projeto + "'. Remova-o ou renomeie o servico.");
            }

            if (membros.Count == 0)
            {
                var opcoes = Opcoes(compose, servico);
                for (var indice = 1; indice <= servico.Replicas; indice++)
                {
                    conteineres.Criar(ServicoConteiner.NomeReplica(servico.Nome, indice), servico.Imagem,
                        servico.Comando, opcoes);
                }

                saida("[" + servico.Nome + "] " + servico.Replicas + " container(s) criado(s)");
            }
            else if (membros.Count != servico.Replicas)
            {
                conteineres.Escalar(servico.Nome, servico.Replicas);
                saida("[" + servico.Nome + "] escalado de " + membros.Count + " para " + servico.Replicas);
            }

            resultado.AddRange(conteineres.ListarGrupo(servico.Nome));
        }

        return resultado;
    }

    public IReadOnlyList<string> Derrubar(string projeto)
    {
        var removidos = new List<string>();
        var lista = ListarProjeto(projeto).OrderByDescending(c => c.CriadoEm).ToList();

        foreach (var conteiner in lista)
        {
            conteineres.Remover(conteiner.Nome, true);
            removidos.Add(conteiner.Nome);
        }

        return removidos;
    }

    public IReadOnlyList<Conteiner> ListarProjeto(string projeto)
    {
        return conteineres.Listar()
            .Where(c => c.Projeto == projeto)
            .OrderBy(c => c.CriadoEm)
            .ToList();
    }

    private static OpcoesConteiner Opcoes(DefinicaoCompose compose, DefinicaoServico servico)
    {
        return new OpcoesConteiner
        {
            Ambiente = servico.Ambiente,
            Limites = servico.Limites,
            Volumes = servico.Volumes,
            Portas = servico.Portas,
            Reinicio = servico.Reinicio,
            Privilegiado = servico.Privilegiado,
            Grupo = servico.Nome,
            Projeto = compose.Projeto
        };
    }
}
