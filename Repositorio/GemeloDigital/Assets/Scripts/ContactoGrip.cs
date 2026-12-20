using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Registra las colisiones de un dedo de la garra con piezas admisibles.
/// </summary>
/// <remarks>
/// Asignar capasPiezas en cada uno de los cuatro dedos. Los colliders de la pieza deben tener un
/// Rigidbody asociado. EstaTocando permite comprobar si el contacto pertenece al mismo cuerpo que
/// sujetan los demás dedos.
/// </remarks>
public class ContactoGrip : MonoBehaviour
{
    [Header("Capa de las piezas")]
    public LayerMask capasPiezas;

    [Header("Estado")]
    [SerializeField] private bool tocandoPieza;
    [SerializeField] private string nombrePieza;

    private readonly HashSet<Collider> contactos =
        new HashSet<Collider>();

    public bool EnContacto => tocandoPieza;

    private bool EsPieza(Collider otro)
    {
        return otro != null
            && otro.enabled
            && otro.gameObject.activeInHierarchy
            && !otro.isTrigger
            && otro.attachedRigidbody != null
            && (capasPiezas.value & (1 << otro.gameObject.layer)) != 0;
    }

    private void OnCollisionEnter(Collision colision)
    {
        Registrar(colision.collider);
    }

    private void OnCollisionStay(Collision colision)
    {
        Registrar(colision.collider);
    }

    private void OnCollisionExit(Collision colision)
    {
        contactos.Remove(colision.collider);
        ActualizarEstado();
    }

    private void Registrar(Collider otro)
    {
        if (!EsPieza(otro))
            return;

        contactos.Add(otro);
        ActualizarEstado();
    }

    private void FixedUpdate()
    {
        contactos.RemoveWhere(otro => !EsPieza(otro));
        ActualizarEstado();
    }

    private void ActualizarEstado()
    {
        tocandoPieza = false;
        nombrePieza = "";

        foreach (Collider contacto in contactos)
        {
            if (!EsPieza(contacto))
                continue;

            tocandoPieza = true;
            nombrePieza = contacto.attachedRigidbody.name;
            break;
        }
    }

    // El controlador comprobará la misma pieza en los cuatro Grip.
    /// <summary>
    /// Distingue el contacto con la pieza objetivo del contacto con otro cuerpo.
    /// </summary>
    public bool EstaTocando(Rigidbody pieza)
    {
        if (pieza == null)
            return false;

        foreach (Collider contacto in contactos)
        {
            if (EsPieza(contacto)
                && contacto.attachedRigidbody == pieza)
            {
                return true;
            }
        }

        return false;
    }

    private void OnDisable()
    {
        contactos.Clear();
        tocandoPieza = false;
        nombrePieza = "";
    }
}
