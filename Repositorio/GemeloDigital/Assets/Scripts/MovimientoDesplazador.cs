using System.Collections;
using System.Collections.Generic;
using UnityEngine;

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

    public void Extender()
    {
        extender = true;
    }

    public void Retraer()
    {
        extender = false;
    }
}