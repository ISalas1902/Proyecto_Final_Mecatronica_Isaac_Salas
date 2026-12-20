using System;
using UnityEngine;

// Una consigna por tramo. El PLC confirma el fin y el rearme antes de admitir otro.
/// <summary>
/// Gestiona la autorización de un tramo automático o de una prueba manual de un eje.
/// </summary>
/// <remarks>
/// Se serializa dentro de los controles de banda, mesa y pórtico. La magnitud de la consigna debe
/// estar entre 1 y 32767 pulsos. En automático el sentido lo proporciona el movimiento. En manual
/// se usa el signo de la consigna. La respuesta del contador no mide la posición mecánica.
/// </remarks>
[Serializable]
public sealed class MotorPaso
{
    public int pulsos = 10;
    [NonSerialized] private int sentidoActual;
    [NonSerialized] private float restante;
    [NonSerialized] private bool enPrueba;
    [NonSerialized] private int signoPrueba;
    public bool EnPrueba => enPrueba;
    public bool ConsignaValida => pulsos != 0 && pulsos >= -32767 && pulsos <= 32767;

    /// <summary>
    /// Solicita la marcha una vez por sentido y habilita el avance virtual tras la respuesta
    /// correspondiente.
    /// </summary>
    public bool PermitirTramo(EjeEstacion eje, int sentido)
    {
        if (!ConsignaValida || !LectorModbusM100.Disponible) return false;
        var plc = LectorModbusM100.Actual;
        if (sentido != sentidoActual)
        {
            if (plc != null && !plc.Mover(eje, sentido * Math.Abs(pulsos))) return false;
            sentidoActual = sentido;
        }
        return plc == null || plc.Respuesta(eje) == RespuestaMarcha.Confirmada;
    }

    /// <summary>
    /// Olvida el sentido del tramo anterior para permitir una nueva petición, incluso en la misma
    /// dirección.
    /// </summary>
    public void FinTramo() => sentidoActual = 0;

    // Devuelve el tiempo de avance virtual con signo en este paso de física.
    /// <summary>
    /// Devuelve el intervalo virtual de avance con signo. La duración de la prueba usa 0,02 s por
    /// pulso y no mide velocidad física.
    /// </summary>
    public float Probar(EjeEstacion eje, ref bool activar, float delta)
    {
        var plc = LectorModbusM100.Actual;
        if (!activar || !LectorModbusM100.Disponible)
        {
            if (enPrueba && plc != null) plc.Cancelar(eje);
            activar = enPrueba = false;
            return 0f;
        }
        if (!enPrueba)
        {
            if (!ConsignaValida || (plc != null && !plc.Mover(eje, pulsos)))
            {
                activar = false;
                Debug.LogWarning("El eje no está disponible o su consigna debe ser de ±1 a ±32767.");
                return 0f;
            }
            enPrueba = true;
            signoPrueba = Math.Sign(pulsos);
            restante = Math.Abs(pulsos) * 0.02f;
        }
        if (plc != null)
        {
            var respuesta = plc.Respuesta(eje);
            if (respuesta == RespuestaMarcha.Pendiente) return 0f;
            if (respuesta == RespuestaMarcha.Rechazada)
            {
                activar = enPrueba = false;
                return 0f;
            }
        }
        if (restante <= 0f)
        {
            if (plc == null || !plc.Ocupado(eje)) activar = enPrueba = false;
            return 0f;
        }
        float paso = Mathf.Min(restante, delta);
        restante -= paso;
        return paso * signoPrueba;
    }
}

