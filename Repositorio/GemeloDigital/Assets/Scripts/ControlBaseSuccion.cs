using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Interpola la posición y la rotación locales de la base del brazo entre dos posturas.
/// </summary>
/// <remarks>
/// Ajustar los dos pares de posición y rotación respecto del padre y la duración en segundos. La
/// orden irAPosicion2 selecciona el destino. EnPosicion1 exige que la base haya completado el
/// regreso.
/// </remarks>
public class ControlBaseSuccion : MonoBehaviour
{
    [Header("Control independiente")]
    public bool irAPosicion2 = false;

    [Min(0.1f)]
    public float duracionRecorrido = 3f;

    [Header("Posiciones locales")]
    public Vector3 posicion1 =
        new Vector3(2.431758f, 8.268253f, -2.097831f);

    public Vector3 posicion2 =
        new Vector3(2.431758f, 7.45f, -2.097831f);

    [Header("Rotaciones locales")]
    public Vector3 rotacion1 = new Vector3(0f, 0f, 90f);
    public Vector3 rotacion2 = new Vector3(0f, 0f, 0f);

    private float progreso;

    public bool EnPosicion1 => !irAPosicion2 && progreso <= 0f;

    private void Start()
    {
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
        transform.localPosition = Vector3.Lerp(
            posicion1,
            posicion2,
            progreso
        );

        transform.localRotation = Quaternion.Slerp(
            Quaternion.Euler(rotacion1),
            Quaternion.Euler(rotacion2),
            progreso
        );
    }

    /// <summary>
    /// Solicita el regreso de la base a la primera postura local.
    /// </summary>
    public void IrAPosicion1()
    {
        irAPosicion2 = false;
    }

    /// <summary>
    /// Solicita el recorrido de la base a la segunda postura local.
    /// </summary>
    public void IrAPosicion2()
    {
        irAPosicion2 = true;
    }
}
