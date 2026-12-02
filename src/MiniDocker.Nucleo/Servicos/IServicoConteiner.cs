using MiniDocker.Nucleo.Modelos;

namespace MiniDocker.Nucleo.Servicos;

public interface IServicoConteiner
{
    Conteiner Criar(string? nome, string imagem, string? comando = null, OpcoesConteiner? opcoes = null);
    Conteiner Iniciar(string nomeOuId, Action<string>? saida = null, bool interativo = false);
    Conteiner Executar(string? nome, string imagem, string? comando = null,
        OpcoesConteiner? opcoes = null, Action<string>? saida = null);
    Conteiner Obter(string nomeOuId);
    IReadOnlyList<Conteiner> Listar();
    Conteiner Parar(string nomeOuId);
    void Remover(string nomeOuId, bool forcar = false);
    int ExecutarNoConteiner(string nomeOuId, string comando);
    ContabilidadeTrabalho Estatisticas(string nomeOuId);
    IReadOnlyList<Conteiner> ListarGrupo(string grupo);
    IReadOnlyList<Conteiner> Escalar(string grupo, int quantidade);
    void LerLogs(string nomeOuId, bool seguir, Action<string> saida, CancellationToken cancelamento = default);
    void LerLogs(IReadOnlyList<string> nomesOuIds, bool seguir, Action<LinhaLog> saida,
        CancellationToken cancelamento = default);
}
