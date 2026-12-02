using MiniDocker.Nucleo.Modelos;

namespace MiniDocker.Nucleo.Repositorios;

public interface IRepositorioImagem
{
    IReadOnlyList<Imagem> ObterTodas();
    Imagem? ObterPorReferencia(string referencia);
    Imagem? Salvar(Imagem imagem);
    void Remover(string id);
}
