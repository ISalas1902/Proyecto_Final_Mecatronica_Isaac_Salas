using UnityEngine;

public class SensorColor : SensorOpticoMesa
{
    public enum ColorPieza { Desconocido, Blanco, Negro, Rojo }
    [Range(0f, 1f)] public float maximoNegro = 0.2f;
    [Range(0f, 1f)] public float minimoBlanco = 0.8f;
    public ColorPieza ColorDetectado { get; private set; }

    protected override bool Evaluar(Color color)
    {
        if (maximoNegro >= minimoBlanco) return false;
        if (Mathf.Max(color.r, Mathf.Max(color.g, color.b)) <= maximoNegro)
            ColorDetectado = ColorPieza.Negro;
        else if (Mathf.Min(color.r, Mathf.Min(color.g, color.b)) >= minimoBlanco)
            ColorDetectado = ColorPieza.Blanco;
        else if (color.r >= minimoBlanco && color.g <= maximoNegro && color.b <= maximoNegro)
            ColorDetectado = ColorPieza.Rojo;
        return ColorDetectado != ColorPieza.Desconocido;
    }

    protected override void ReiniciarLectura() => ColorDetectado = ColorPieza.Desconocido;
}

