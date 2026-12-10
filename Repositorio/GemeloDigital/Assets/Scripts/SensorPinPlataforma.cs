using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class SensorPinPlataforma : HazEstacion
{
    public LayerMask capaPin;

    [SerializeField]
    private bool hazInterrumpido;

    public bool PinLocal => hazInterrumpido;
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
