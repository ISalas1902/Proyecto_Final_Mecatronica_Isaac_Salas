using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Reúne los contactos de un cabezal óptico y obtiene el color del material de una única pieza.
/// </summary>
/// <remarks>
/// Configurar las capas de las piezas en los componentes derivados. El Renderer debe proporcionar
/// _BaseColor o _Color. Una lectura con dos cuerpos distintos se descarta. La fotocélula %M107
/// puede disparar la medición local en manual si se habilita esa opción.
/// </remarks>
public abstract class SensorOpticoMesa : MonoBehaviour
{
    public LayerMask capasPiezas;
    public bool medir;
    private readonly HashSet<Collider> contactos = new HashSet<Collider>();
    public Rigidbody CuerpoMedido { get; private set; }
    public bool MedicionValida { get; private set; }
    public bool MedicionRealizada { get; private set; }
    [Tooltip("Activa la medición local con la fotocélula física de opacidad cuando corresponde a este cabezal.")]
    [SerializeField] private bool dispararConOpacidad;
    public bool VinculadoAOpacidad => dispararConOpacidad;
    private bool disparoAnterior;
    /// <summary>
    /// Interpreta el color leído. El valor de retorno indica si el cabezal pudo producir un
    /// resultado.
    /// </summary>
    protected abstract bool Evaluar(Color color);
    /// <summary>
    /// Restablece la categoría de la última muestra al estado sin lectura.
    /// </summary>
    protected abstract void ReiniciarLectura();

    private bool Detectable(Collider c)
    {
        return c != null && c.enabled && c.gameObject.activeInHierarchy && !c.isTrigger &&
            (capasPiezas.value & (1 << c.gameObject.layer)) != 0;
    }

    protected virtual void OnTriggerEnter(Collider c) { if (Detectable(c)) contactos.Add(c); }
    protected virtual void OnTriggerStay(Collider c) { if (Detectable(c)) contactos.Add(c); }
    protected virtual void OnTriggerExit(Collider c) { contactos.Remove(c); }
    protected virtual void LateUpdate()
    {
        bool disparo = dispararConOpacidad && LectorModbusM100.Detecta(107);
        bool nuevaDeteccion = disparo && !disparoAnterior && contactos.Count > 0;
        disparoAnterior = disparo;
        if (!medir && (ControlSecuencia.EnAutomatico || !nuevaDeteccion)) return;
        medir = false;
        Medir();
    }

    /// <summary>
    /// Acepta un único cuerpo, obtiene el color de su material compartido y delega la evaluación en
    /// el cabezal concreto.
    /// </summary>
    public void Medir()
    {
        LimpiarResultado();
        MedicionRealizada = true;
        contactos.RemoveWhere(c => !Detectable(c));
        Rigidbody pieza = null;
        foreach (Collider contacto in contactos)
        {
            var otra = contacto.attachedRigidbody;
            if (otra == null) continue;
            if (pieza != null && pieza != otra) return;
            pieza = otra;
        }
        if (pieza == null) return;
        var visual = pieza.GetComponentInChildren<Renderer>();
        var material = visual != null ? visual.sharedMaterial : null;
        if (material == null) return;
        string propiedad = material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
        if (!material.HasProperty(propiedad) || !Evaluar(material.GetColor(propiedad))) return;
        CuerpoMedido = pieza;
        MedicionValida = true;
    }

    /// <summary>
    /// Descarta las banderas, la identidad y el valor específico del cabezal.
    /// </summary>
    public void LimpiarResultado()
    {
        MedicionRealizada = MedicionValida = false;
        CuerpoMedido = null;
        ReiniciarLectura();
    }

    protected virtual void OnDisable()
    {
        contactos.Clear();
        disparoAnterior = medir = false;
        LimpiarResultado();
    }
}

