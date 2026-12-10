using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class ArrastreBanda : MonoBehaviour
{
    public ControlBandas controlBandas;

    [Tooltip("Dirección de avance en los ejes globales de Unity.")]
    public Vector3 direccionMundo = Vector3.forward;

    [Min(0f)]
    public float velocidad = 0.2f;

    private Rigidbody cuerpo;

    private void Awake()
    {
        cuerpo = GetComponent<Rigidbody>();

        if (controlBandas == null)
            controlBandas = GetComponent<ControlBandas>();
    }

    private void FixedUpdate()
    {
        if (controlBandas == null || !controlBandas.encendido)
            return;

        Vector3 desplazamiento =
            direccionMundo.normalized * velocidad
            * controlBandas.SignoSentido * Time.fixedDeltaTime;

        Vector3 posicionOriginal = cuerpo.position;

        // Simula una superficie que avanza, manteniendo
        // la banda en su ubicación.
        cuerpo.position = posicionOriginal - desplazamiento;
        cuerpo.MovePosition(posicionOriginal);
    }
}
