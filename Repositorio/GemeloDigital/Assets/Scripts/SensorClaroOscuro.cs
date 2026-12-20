using UnityEngine;

/// <summary>
/// Calcula en S4 un índice auxiliar de brillo a partir de los canales RGB de la pieza.
/// </summary>
/// <remarks>
/// Ajustar umbralClaro entre cero y uno. El valor calculado se limita al mismo intervalo. Un brillo
/// igual al umbral se clasifica como claro. Comprobar MedicionValida antes de interpretar un valor
/// cero.
/// </remarks>
public class SensorClaroOscuro : SensorOpticoMesa
{
    public enum Resultado { SinLectura, Oscuro, Claro }
    [Range(0f, 1f)] public float umbralClaro = 0.5f;
    public Resultado ResultadoDetectado { get; private set; }
    public float BrilloMedido { get; private set; }

    /// <summary>
    /// Pondera los canales RGB y clasifica el brillo según el umbral de claridad.
    /// </summary>
    protected override bool Evaluar(Color color)
    {
        BrilloMedido = Mathf.Clamp01(0.299f * color.r + 0.587f * color.g + 0.114f * color.b);
        ResultadoDetectado = BrilloMedido >= umbralClaro ? Resultado.Claro : Resultado.Oscuro;
        return true;
    }

    protected override void ReiniciarLectura()
    {
        BrilloMedido = 0f;
        ResultadoDetectado = Resultado.SinLectura;
    }
}

