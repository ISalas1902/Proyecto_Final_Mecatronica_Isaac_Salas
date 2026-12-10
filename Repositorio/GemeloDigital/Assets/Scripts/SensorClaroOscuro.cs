using UnityEngine;

public class SensorClaroOscuro : SensorOpticoMesa
{
    public enum Resultado { SinLectura, Oscuro, Claro }
    [Range(0f, 1f)] public float umbralClaro = 0.5f;
    public Resultado ResultadoDetectado { get; private set; }
    public float BrilloMedido { get; private set; }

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

