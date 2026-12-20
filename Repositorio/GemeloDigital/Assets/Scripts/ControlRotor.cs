using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Anima el rotor alrededor de su eje Y local según el sentido de transporte.
/// </summary>
/// <remarks>
/// Enlazar bandaAsociada para seguir su estado o utilizar el mando independiente. La velocidad se
/// expresa en grados por segundo. La rotación representa la marcha visual. Para comprobar el
/// transporte físico virtual, inspeccionar ArrastreBanda.
/// </remarks>
public class ControlRotor : MonoBehaviour
{
    [Header("Control del motor")]
    public bool encendido = false;
    public ControlBandas bandaAsociada;

    [Header("Velocidad en grados por segundo")]
    public float velocidad = 90f;

    private void Update()
    {
        bool enMarcha = bandaAsociada != null ? bandaAsociada.isActiveAndEnabled && bandaAsociada.encendido : encendido;
        float sentido = bandaAsociada != null ? bandaAsociada.SignoSentido : 1f;
        if (enMarcha)
        {
            transform.Rotate(
                0f,
                sentido * velocidad * Time.deltaTime,
                0f,
                Space.Self
            );
        }
    }

    /// <summary>
    /// Habilita el giro independiente cuando no hay una banda asociada.
    /// </summary>
    public void Encender()
    {
        encendido = true;
    }

    /// <summary>
    /// Deshabilita el mando independiente del rotor.
    /// </summary>
    public void Apagar()
    {
        encendido = false;
    }
}
