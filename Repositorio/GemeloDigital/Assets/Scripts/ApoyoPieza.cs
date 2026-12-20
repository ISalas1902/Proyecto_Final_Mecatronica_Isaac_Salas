using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Registra colisiones que sostienen una pieza dinámica por debajo de su centro de masa.
/// </summary>
/// <remarks>
/// Las clases derivadas requieren una superficie activa con Is Trigger desactivado. Verificar que
/// el collider corresponda al objeto o al Rigidbody del componente. ContienePieza busca el cuerpo
/// solicitado. Un roce lateral queda fuera del criterio de apoyo si la normal no tiene suficiente
/// componente vertical.
/// </remarks>
public abstract class ApoyoPieza : MonoBehaviour
{
    [Tooltip("Collider físico de la superficie que recibe la pieza. Is Trigger desactivado.")]
    public Collider superficie;
    private readonly HashSet<Collider> apoyos = new HashSet<Collider>();

    protected virtual bool RequiereRigidbody => false;
    public bool Configurado => superficie != null && superficie.enabled &&
        superficie.gameObject.activeInHierarchy && !superficie.isTrigger &&
        (superficie.attachedRigidbody == null
            ? !RequiereRigidbody && superficie.gameObject == gameObject
            : superficie.attachedRigidbody.gameObject == gameObject);

    protected virtual void Awake()
    {
        if (superficie == null)
            superficie = GetComponent<Collider>();
    }

    /// <summary>
    /// Comprueba que el cuerpo dinámico indicado sigue en contacto con la superficie de apoyo.
    /// </summary>
    public bool ContienePieza(Rigidbody pieza)
    {
        if (!isActiveAndEnabled || !Configurado || pieza == null || pieza.isKinematic)
            return false;
        foreach (Collider apoyo in apoyos)
        {
            if (apoyo != null && apoyo.enabled && apoyo.gameObject.activeInHierarchy &&
                apoyo.attachedRigidbody == pieza)
                return true;
        }
        return false;
    }

    protected virtual void OnCollisionEnter(Collision contacto) { Registrar(contacto); }
    protected virtual void OnCollisionStay(Collision contacto) { Registrar(contacto); }

    /// <summary>
    /// Filtra los contactos por superficie, altura y orientación de la normal antes de aceptar el
    /// apoyo.
    /// </summary>
    private void Registrar(Collision contacto)
    {
        if (!isActiveAndEnabled || !Configurado || contacto.rigidbody == null)
            return;
        bool apoyada = false;
        for (int i = 0; i < contacto.contactCount; i++)
        {
            ContactPoint punto = contacto.GetContact(i);
            if (punto.thisCollider == superficie &&
                punto.point.y < contacto.rigidbody.worldCenterOfMass.y &&
                Mathf.Abs(punto.normal.y) >= 0.7f)
            {
                apoyada = true;
                break;
            }
        }
        if (apoyada)
            apoyos.Add(contacto.collider);
        else
            apoyos.Remove(contacto.collider);
    }

    /// <summary>
    /// Elimina los contactos del cuerpo retirado durante una recarga.
    /// </summary>
    internal void LiberarPiezaRetirada(Rigidbody pieza)
    {
        apoyos.RemoveWhere(collider => collider == null || collider.attachedRigidbody == pieza);
    }

    protected virtual void OnCollisionExit(Collision contacto) { apoyos.Remove(contacto.collider); }
    protected virtual void OnDisable() { apoyos.Clear(); }
}
