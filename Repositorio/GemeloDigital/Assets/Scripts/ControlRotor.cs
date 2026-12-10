using System.Collections;
using System.Collections.Generic;
using UnityEngine;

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

    public void Encender()
    {
        encendido = true;
    }

    public void Apagar()
    {
        encendido = false;
    }
}
