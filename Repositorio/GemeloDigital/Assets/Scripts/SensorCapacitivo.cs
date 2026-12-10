using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class SensorCapacitivo : MonoBehaviour
{
    public LayerMask capasDetectables;

    [SerializeField]
    private bool piezaDetectada;

    private readonly HashSet<Collider> contactos =
        new HashSet<Collider>();

    public bool PresenciaLocal => piezaDetectada;
    public bool PiezaDetectada => piezaDetectada || LectorModbusM100.Detecta(104);

    public bool ContienePieza(Rigidbody esperada)
    {
        if (!isActiveAndEnabled || esperada == null)
            return false;

        foreach (Collider c in contactos)
        {
            if (c != null && c.enabled && c.gameObject.activeInHierarchy &&
                !c.isTrigger && EsDetectable(c) && c.attachedRigidbody == esperada)
                return true;
        }
        return false;
    }

    private bool EsDetectable(Collider otro)
    {
        return (capasDetectables.value &
                (1 << otro.gameObject.layer)) != 0;
    }

    private void OnTriggerEnter(Collider otro)
    {
        Registrar(otro);
    }

    private void OnTriggerStay(Collider otro)
    {
        Registrar(otro);
    }

    private void Registrar(Collider otro)
    {
        if (otro.isTrigger || !EsDetectable(otro))
            return;

        contactos.Add(otro);
        piezaDetectada = contactos.Count > 0;
    }

    private void OnTriggerExit(Collider otro)
    {
        contactos.Remove(otro);
        piezaDetectada = contactos.Count > 0;
    }

    private void FixedUpdate()
    {
        contactos.RemoveWhere(c =>
            c == null ||
            !c.enabled ||
            !c.gameObject.activeInHierarchy ||
            c.isTrigger ||
            !EsDetectable(c)
        );

        piezaDetectada = contactos.Count > 0;
    }

    private void OnDisable()
    {
        contactos.Clear();
        piezaDetectada = false;
    }
}
