using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Coordina las transformaciones del motor, el soporte y la placa de unión durante el giro del
/// brazo.
/// </summary>
/// <remarks>
/// Asignar motorRot, soporteCor y placaUnion y configurar las dos posturas locales de cada
/// elemento. EnPosicion1 y EnPosicion2 combinan la orden con el progreso del recorrido. Una
/// referencia ausente impide iniciar el montaje.
/// </remarks>
public class ControlPosturasBrazo : MonoBehaviour
{
    [Header("Componentes")]
    public Transform motorRot;
    public Transform soporteCor;
    public Transform placaUnion;

    [Header("Control")]
    public bool irAPosicion2 = false;

    [Min(0.1f)]
    public float duracionRecorrido = 3f;

    [Header("MotorRot - Rotaciones locales")]
    public Vector3 motorRot1 = new Vector3(-90f, 12f, -90f);
    public Vector3 motorRot2 = new Vector3(-90f, 110f, -90f);

    [Header("SoporteCor - Rotaciones locales")]
    public Vector3 soporteCorRot1 = new Vector3(0f, -40f, -90f);
    public Vector3 soporteCorRot2 = new Vector3(0f, 59f, -90f);

    [Header("PlacaUnion - Posiciones locales")]
    public Vector3 placaPos1 = new Vector3(-0.44f, 0.17f, 4.83f);
    public Vector3 placaPos2 = new Vector3(-0.44f, 0.65f, 5.818f);

    [Header("PlacaUnion - Rotaciones locales")]
    public Vector3 placaRot1 = new Vector3(-38f, 0f, 0f);
    public Vector3 placaRot2 = new Vector3(60f, 0f, 0f);

    private float progreso;
    public bool EnPosicion2 => irAPosicion2 && progreso >= 1f;
    public bool EnPosicion1 => !irAPosicion2 && progreso <= 0f;

    private void Start()
    {
        if (motorRot == null || soporteCor == null || placaUnion == null)
        {
            Debug.LogError("Asigna todos los componentes del brazo.", this);
            enabled = false;
            return;
        }

        progreso = irAPosicion2 ? 1f : 0f;
        AplicarPostura();
    }

    private void Update()
    {
        float destino = irAPosicion2 ? 1f : 0f;

        progreso = Mathf.MoveTowards(
            progreso,
            destino,
            Time.deltaTime / Mathf.Max(0.1f, duracionRecorrido)
        );

        AplicarPostura();
    }

    private void AplicarPostura()
    {
        motorRot.localRotation = Quaternion.Slerp(
            Quaternion.Euler(motorRot1),
            Quaternion.Euler(motorRot2),
            progreso
        );

        soporteCor.localRotation = Quaternion.Slerp(
            Quaternion.Euler(soporteCorRot1),
            Quaternion.Euler(soporteCorRot2),
            progreso
        );

        placaUnion.localPosition = Vector3.Lerp(
            placaPos1,
            placaPos2,
            progreso
        );

        placaUnion.localRotation = Quaternion.Slerp(
            Quaternion.Euler(placaRot1),
            Quaternion.Euler(placaRot2),
            progreso
        );
    }

    /// <summary>
    /// Ordena la primera configuración coordinada del motor, soporte y placa.
    /// </summary>
    public void IrAPosicion1()
    {
        irAPosicion2 = false;
    }

    /// <summary>
    /// Ordena la segunda configuración coordinada del motor, soporte y placa.
    /// </summary>
    public void IrAPosicion2()
    {
        irAPosicion2 = true;
    }
}
