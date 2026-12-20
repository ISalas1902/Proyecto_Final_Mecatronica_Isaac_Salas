using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Extiende y retrae el cabezal de altura S2 en coordenadas locales.
/// </summary>
/// <remarks>
/// Configurar los dos extremos del recorrido y la velocidad. Fuera del automático también
/// intervienen las marcas %M105 y %M106. EstaExtendido y EstaRetraido usan la distancia al destino
/// virtual. Estos indicadores son independientes de la lectura de altura.
/// </remarks>
public class MovimientoDesplazador : MonoBehaviour
{
    public bool extender = false;

    [Min(0f)]
    public float velocidad = 0.1f;

    public Vector3 posicionRetraida =
        new Vector3(1.168494f, -0.005303955f, 0.9500043f);

    public Vector3 posicionExtendida =
        new Vector3(-0.973f, -0.004f, 0.9500043f);

    public bool EstaRetraido =>
        Vector3.Distance(transform.localPosition, posicionRetraida)
        <= 0.001f;

    public bool EstaExtendido =>
        Vector3.Distance(transform.localPosition, posicionExtendida)
        <= 0.001f;

    private void Update()
    {
        bool extendidoPlanta = !ControlSecuencia.EnAutomatico && LectorModbusM100.Detecta(106) &&
            !LectorModbusM100.Detecta(105);
        Vector3 destino = (extender || extendidoPlanta)
            ? posicionExtendida
            : posicionRetraida;

        transform.localPosition = Vector3.MoveTowards(
            transform.localPosition,
            destino,
            Mathf.Max(0f, velocidad) * Time.deltaTime
        );
    }

    /// <summary>
    /// Selecciona el extremo de medición como destino del desplazador.
    /// </summary>
    public void Extender()
    {
        extender = true;
    }

    /// <summary>
    /// Retira la orden local de extensión. En manual se sigue considerando el estado de los finales
    /// de carrera.
    /// </summary>
    public void Retraer()
    {
        extender = false;
    }
}