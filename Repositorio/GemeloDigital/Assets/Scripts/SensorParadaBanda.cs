using UnityEngine;

// Solo informa del haz y del cuerpo detectado. La secuencia manda la banda.
[DisallowMultipleComponent]
public class SensorParadaBanda : HazEstacion
{
    [Header("Detección")]
    public LayerMask capasPiezas;
    [Header("Estado del sensor")]
    [SerializeField] private bool hazInterrumpido;
    [SerializeField] private Rigidbody cuerpoDetectado;
    [SerializeField] private bool lecturaValida;

    public bool HazInterrumpido => hazInterrumpido;
    public Rigidbody CuerpoDetectado => cuerpoDetectado;
    public bool LecturaValida => lecturaValida;
    public bool Configurado => salidaHaz != null && llegadaHaz != null &&
        capasPiezas.value != 0 &&
        (llegadaHaz.position - salidaHaz.position).sqrMagnitude > 0.000001f;

    private void FixedUpdate()
    {
        ActualizarLectura();
    }

    public void ActualizarLectura()
    {
        lecturaValida = isActiveAndEnabled && Configurado;
        if (!lecturaValida)
        {
            hazInterrumpido = false;
            cuerpoDetectado = null;
            return;
        }

        bool anterior = hazInterrumpido;
        Physics.SyncTransforms();
        hazInterrumpido = Physics.Linecast(salidaHaz.position, llegadaHaz.position,
            out RaycastHit impacto, capasPiezas, QueryTriggerInteraction.Ignore);
        cuerpoDetectado = hazInterrumpido ? impacto.rigidbody : null;

        if (anterior != hazInterrumpido)
            Debug.Log(hazInterrumpido ? "Banda de piezas | Haz interrumpido."
                                     : "Banda de piezas | Haz libre.", this);
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        lecturaValida = false;
        hazInterrumpido = false;
        cuerpoDetectado = null;
    }

    protected override int BitHaz => 113;
    protected override bool OcupacionLocal => hazInterrumpido;
}
