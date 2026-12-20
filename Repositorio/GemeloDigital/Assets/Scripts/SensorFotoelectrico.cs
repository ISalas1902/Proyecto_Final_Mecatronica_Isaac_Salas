using UnityEngine;

/// <summary>
/// Detecta la entrada del portapiezas mediante el segmento entre emisor y receptor.
/// </summary>
/// <remarks>
/// Asignar ambos extremos y capasDetectables. La polaridad física de %M114 se fija en
/// LectorModbusM100. HazLocal corresponde a la escena. HazCambiado informa del estado combinado. La
/// recepción conectada toma la muestra local por separado.
/// </remarks>
public class SensorFotoelectrico : HazEstacion
{
    public LayerMask capasDetectables;
    public event System.Action<bool> HazCambiado;

    [SerializeField]
    private bool hazInterrumpido;

    private bool interrumpidoAnterior;
    public bool HazInterrumpido => InterrumpidoVisible;
    public bool HazLocal => hazInterrumpido;
    public bool MuestraLocalValida => hayLectura && isActiveAndEnabled &&
        salidaHaz != null && llegadaHaz != null && capasDetectables.value != 0 &&
        (llegadaHaz.position - salidaHaz.position).sqrMagnitude > 0.000001f;
    private bool hayLectura;
    protected override bool NivelBajo => LectorModbusM100.Actual == null ||
        LectorModbusM100.Actual.HazActivoEnCero;

    private void FixedUpdate()
    {
        if (salidaHaz == null || llegadaHaz == null)
            return;

        bool interrumpidoAhora = Physics.Linecast(
            salidaHaz.position,
            llegadaHaz.position,
            capasDetectables,
            QueryTriggerInteraction.Ignore
        );

        hayLectura = true;
        hazInterrumpido = interrumpidoAhora;
        bool efectivo = InterrumpidoVisible;
        if (interrumpidoAnterior != efectivo)
        {
            interrumpidoAnterior = efectivo;
            HazCambiado?.Invoke(efectivo);
        }
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        hayLectura = interrumpidoAnterior = hazInterrumpido = false;
    }
    protected override int BitHaz => 114;
    protected override bool OcupacionLocal => hazInterrumpido;
}
