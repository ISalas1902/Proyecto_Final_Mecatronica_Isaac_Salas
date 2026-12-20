using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Confirma en S5 la presencia del cuerpo que completó el recorrido de inspección.
/// </summary>
/// <remarks>
/// Seleccionar capasDetectables y comprobar el volumen de detección. La marca asociada es %M104.
/// PresenciaLocal indica ocupación virtual. ContienePieza verifica la identidad. PiezaDetectada
/// también admite la indicación física para la vista combinada.
/// </remarks>
public class SensorCapacitivo : MonoBehaviour
{
    public LayerMask capasDetectables;

    [SerializeField]
    private bool piezaDetectada;

    private readonly HashSet<Collider> contactos =
        new HashSet<Collider>();

    public bool PresenciaLocal => piezaDetectada;
    public bool PiezaDetectada => piezaDetectada || LectorModbusM100.Detecta(104);

    /// <summary>
    /// Examina los contactos válidos de la simulación y exige que uno pertenezca al cuerpo
    /// esperado.
    /// </summary>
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
