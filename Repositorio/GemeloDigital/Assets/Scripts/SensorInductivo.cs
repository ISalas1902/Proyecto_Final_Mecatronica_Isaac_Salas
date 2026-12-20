using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Registra los cuerpos presentes y reconoce metal en el tope o en la estación S1.
/// </summary>
/// <remarks>
/// La función depende de la instancia. ControlSecuencia asigna %M100 al tope y ControlPlataforma
/// asigna %M103 a S1. Revisar la etiqueta metal en el collider. MetalLocal se limita a la
/// simulación. En automático, IntentarLeerMaterial contrasta la identidad del cuerpo y descarta
/// interferencias.
/// </remarks>
public class SensorInductivo : MonoBehaviour
{
    [SerializeField]
    private bool detectandoMetal;

    private readonly HashSet<Collider> metales =
        new HashSet<Collider>();

    // La ocupación identifica en la simulación la pieza presente, incluido el plástico.
    private readonly HashSet<Collider> contactos = new HashSet<Collider>();

    [SerializeField] private int entradaPlc = 103;
    /// <summary>
    /// Asocia la instancia con la marca de su función en el tope o la mesa.
    /// </summary>
    internal void ConfigurarEntrada(int bit) { entradaPlc = bit; }
    // Independiente del bit remoto. La señal combinada se conserva para el modo manual.
    public bool MetalLocal => detectandoMetal;
    public bool DetectandoMetal => detectandoMetal || LectorModbusM100.Detecta(entradaPlc);

    // Señal emitida cuando cambia la detección.
    public event Action<bool> DeteccionCambiada;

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
        if (!isActiveAndEnabled)
            return;

        contactos.Add(otro);
        if (otro.CompareTag("metal"))
            metales.Add(otro);
        else
            metales.Remove(otro);

        ActualizarDeteccion(metales.Count > 0);
    }

    private void OnTriggerExit(Collider otro)
    {
        if (!isActiveAndEnabled)
            return;

        contactos.Remove(otro);
        metales.Remove(otro);
        ActualizarDeteccion(metales.Count > 0);
    }

    /// <summary>
    /// Devuelve true si el cuerpo está presente y la lectura es inequívoca. Solo entonces
    /// interpretar esMetal como clasificación.
    /// </summary>
    public bool IntentarLeerMaterial(Rigidbody esperada, out bool esMetal)
    {
        esMetal = false;
        if (esperada == null || !isActiveAndEnabled)
            return false;

        contactos.RemoveWhere(ContactoInactivo);
        metales.RemoveWhere(ContactoInactivo);
        ActualizarDeteccion(metales.Count > 0);

        bool presente = false;
        foreach (Collider c in contactos)
        {
            if (c.attachedRigidbody != esperada)
                continue;
            if (!c.isTrigger)
                presente = true;
            if (metales.Contains(c))
                esMetal = true;
        }

        // Si el inductivo está encendido por otro cuerpo, la lectura es ambigua.
        bool sinInterferencia = esMetal == detectandoMetal;
        // La clasificación corresponde al cuerpo virtual identificado. La marca
        // remota se consulta en el monitor y no puede reclasificar una pieza.
        if (!ControlSecuencia.EnAutomatico)
            esMetal |= LectorModbusM100.Detecta(entradaPlc);
        return presente && sinInterferencia;
    }

    private static bool ContactoInactivo(Collider c)
    {
        return c == null || !c.enabled || !c.gameObject.activeInHierarchy;
    }

    private void ActualizarDeteccion(bool nuevoEstado)
    {
        // Avisamos únicamente cuando cambia la señal.
        if (detectandoMetal == nuevoEstado)
            return;

        detectandoMetal = nuevoEstado;
        DeteccionCambiada?.Invoke(detectandoMetal);
    }

    private void OnDisable()
    {
        contactos.Clear();
        metales.Clear();
        ActualizarDeteccion(false);
    }
}
