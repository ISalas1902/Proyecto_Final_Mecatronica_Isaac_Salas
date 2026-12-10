using System.Collections;
using System.Collections.Generic;
using UnityEngine;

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

    public void Subir()
    {
        subir = true;
    }

    public void Bajar()
    {
        subir = false;
    }
}
