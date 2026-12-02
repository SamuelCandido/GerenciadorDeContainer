using System.Globalization;

namespace MiniDocker.Nucleo.Modelos;

public static class Unidades
{
    public static long LerBytes(string texto)
    {
        var valor = texto.Trim().ToLowerInvariant().TrimEnd('b');
        long multiplicador = 1;

        if (valor.Length > 0)
        {
            var sufixo = valor[valor.Length - 1];
            if (sufixo == 'k' || sufixo == 'm' || sufixo == 'g')
            {
                if (sufixo == 'k')
                {
                    multiplicador = 1L << 10;
                }
                else if (sufixo == 'm')
                {
                    multiplicador = 1L << 20;
                }
                else
                {
                    multiplicador = 1L << 30;
                }

                valor = valor.Substring(0, valor.Length - 1);
            }
        }

        if (!long.TryParse(valor, out var numero) || numero <= 0)
        {
            throw new ArgumentException("Memoria invalida: '" + texto + "'. Exemplos: 256m, 1g.");
        }

        return numero * multiplicador;
    }

    // Converte nucleos (ex.: 0.5) para % da maquina inteira.
    public static int LerPercentualCpu(string texto)
    {
        if (!double.TryParse(texto, NumberStyles.Float, CultureInfo.InvariantCulture, out var cpus) || cpus <= 0)
        {
            throw new ArgumentException("--cpus invalido: '" + texto + "'. Exemplo: 0.5");
        }

        var nucleos = Environment.ProcessorCount;
        if (cpus > nucleos)
        {
            throw new ArgumentException("--cpus " + texto + " excede os " + nucleos + " nucleos desta maquina.");
        }

        return Math.Clamp((int)Math.Ceiling(cpus / nucleos * 100), 1, 100);
    }

    public static int LerInteiro(string texto, string opcao)
    {
        if (int.TryParse(texto, out var numero))
        {
            return numero;
        }

        throw new ArgumentException(opcao + " invalido: '" + texto + "'.");
    }
}
