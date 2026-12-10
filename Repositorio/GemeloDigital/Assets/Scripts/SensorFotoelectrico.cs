using UnityEngine;

public class SensorFotoelectrico : HazEstacion
{
    public LayerMask capasDetectables;
    public event System.Action<bool> HazCambiado;

    [SerializeField]
    private bool hazInterrumpido;

    private bool interrumpidoAnterior;
    public bool HazInterrumpido => InterrumpidoVisible;
    protected override bool NivelBajo => true;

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
        interrumpidoAnterior = hazInterrumpido = false;
    }
    protected override int BitHaz => 114;
    protected override bool OcupacionLocal => hazInterrumpido;
}
