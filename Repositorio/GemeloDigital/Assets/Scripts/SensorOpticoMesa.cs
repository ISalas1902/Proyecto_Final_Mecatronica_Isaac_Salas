using System.Collections.Generic;
using UnityEngine;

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
    protected abstract bool Evaluar(Color color);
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

