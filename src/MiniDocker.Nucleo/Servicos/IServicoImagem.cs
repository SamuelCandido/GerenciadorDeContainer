using MiniDocker.Nucleo.Modelos;

namespace MiniDocker.Nucleo.Servicos;

public interface IServicoImagem
{
    Imagem Construir(
        string contexto,
        string referencia,
        string? arquivo = null,
        Action<string>? saida = null,
        string? comando = null,
        IReadOnlyDictionary<string, string>? ambiente = null);

    IReadOnlyList<Imagem> Listar();
    Imagem Obter(string referenciaOuId);
    void Remover(string referenciaOuId);
    Imagem Commit(Conteiner conteiner, string referencia);
    void Exportar(string referenciaOuId, string arquivoZip);
    Imagem Importar(string arquivoZip);
}
