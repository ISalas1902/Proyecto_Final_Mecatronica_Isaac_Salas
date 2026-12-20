using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Localiza la referencia de la mesa mediante un haz y la capa del pin.
/// </summary>
/// <remarks>
/// Configurar los extremos, capaPin y la polaridad de %M108. Esta referencia es independiente de
/// las cinco estaciones de inspección. PinLocal muestra el resultado del segmento en Unity.
/// LeerPinPlanta informa por separado si la muestra remota está disponible y cuál es su estado.
/// </remarks>
public class SensorPinPlataforma : HazEstacion
{
    public LayerMask capaPin;

    [SerializeField]
    private bool hazInterrumpido;

    public bool PinLocal => hazInterrumpido;
    /// <summary>
    /// Devuelve la disponibilidad de %M108 y entrega la presencia tras normalizar la polaridad.
    /// </summary>
    public bool LeerPinPlanta(out bool presente)
    {
        presente = false;
        var plc = LectorModbusM100.Actual;
        if (plc == null || !plc.IntentarLeerBit(108, out bool valor)) return false;
        presente = valor != activoEnCero;
        return true;
    }

    public bool Configurado =>
        salidaHaz != null &&
        llegadaHaz != null &&
        capaPin.value != 0;

    /// <summary>
    /// Actualiza PinLocal mediante el haz y devuelve la indicación combinada de referencia.
    /// </summary>
    public bool Leer()
    {
        hazInterrumpido = Configurado && Physics.Linecast(
            salidaHaz.position,
            llegadaHaz.position,
            capaPin,
            QueryTriggerInteraction.Ignore
        );

        return InterrumpidoVisible;
    }

    private void FixedUpdate() { Leer(); }
    protected override int BitHaz => 108;
    protected override bool OcupacionLocal => hazInterrumpido;
}
