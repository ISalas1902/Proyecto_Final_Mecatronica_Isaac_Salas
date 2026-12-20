using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Desplaza el tope del portapiezas entre dos posiciones sobre el eje Y local.
/// </summary>
/// <remarks>
/// Ajustar posicionAbajo, posicionArriba y velocidad con respecto al padre del Rigidbody. El
/// retardo de prueba comienza cuando cambia la orden. Subir y Bajar modifican la consigna y el
/// movimiento se aplica en FixedUpdate.
/// </remarks>
[RequireComponent(typeof(Rigidbody))]
public class ControlPiston : MonoBehaviour
{
    public float posicionAbajo = 0.655f;
    public float posicionArriba = 0.87f;

    [Min(0.001f)]
    public float velocidad = 0.2f;

    public bool subir = false;

    private Rigidbody cuerpo;
    internal float RetardoPrueba { get; set; }
    private bool ordenAnterior;
    private float moverDesde;

    private void Awake()
    {
        cuerpo = GetComponent<Rigidbody>();
    }

    private void FixedUpdate()
    {
        if (ordenAnterior != subir)
        {
            ordenAnterior = subir;
            moverDesde = Time.fixedTime + RetardoPrueba;
        }
        if (Time.fixedTime < moverDesde) return;
        Transform padre = transform.parent;

        // Convertimos la posición física a coordenadas del padre.
        Vector3 posicionLocal = padre != null
            ? padre.InverseTransformPoint(cuerpo.position)
            : cuerpo.position;

        float destino = subir ? posicionArriba : posicionAbajo;

        posicionLocal.y = Mathf.MoveTowards(
            posicionLocal.y,
            destino,
            velocidad * Time.fixedDeltaTime
        );

        Vector3 posicionMundo = padre != null
            ? padre.TransformPoint(posicionLocal)
            : posicionLocal;

        cuerpo.MovePosition(posicionMundo);
    }

    /// <summary>
    /// Solicita la posición superior del tope. El movimiento respeta el retardo configurado para la
    /// prueba.
    /// </summary>
    public void Subir()
    {
        subir = true;
    }

    /// <summary>
    /// Solicita el descenso al extremo inferior del recorrido local.
    /// </summary>
    public void Bajar()
    {
        subir = false;
    }
}
