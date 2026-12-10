using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class SensorAlmacen : HazEstacion
{

    [Header("Deteccion")]
    public LayerMask capasPiezas;

    [Header("Estado")]
    [SerializeField] private bool hazInterrumpido;
    [SerializeField] private string nombrePieza;

    [Header("Conteo de esta ejecucion")]
    [SerializeField] private int piezasDepositadas;

    private Rigidbody piezaDetectada;

    private readonly HashSet<Rigidbody> piezasContadas =
        new HashSet<Rigidbody>();

    private readonly HashSet<Rigidbody> piezasVistas =
    new HashSet<Rigidbody>();

    public bool HazInterrumpido => hazInterrumpido;
    public Rigidbody PiezaDetectada => piezaDetectada;
    public int PiezasDepositadas => piezasDepositadas;
    public bool Configurado => salidaHaz != null && llegadaHaz != null &&
        salidaHaz.gameObject.activeInHierarchy && llegadaHaz.gameObject.activeInHierarchy &&
        capasPiezas.value != 0 &&
        (llegadaHaz.position - salidaHaz.position).sqrMagnitude > 0.000001f;
    public bool LecturaValida { get; private set; }

    private void Awake()
    {
        piezasDepositadas = 0;
        piezasContadas.Clear();
        piezasVistas.Clear();
    }

    private void Start()
    {
        if (!Configurado)
        {
            Debug.LogError(
                "Asigna los extremos del haz y la capa de las piezas.",
                this
            );

            enabled = false;
        }
    }

    private void FixedUpdate()
    {
        Leer();
    }

    public void Leer()
    {
        LecturaValida = false;
        hazInterrumpido = false;
        piezaDetectada = null;
        nombrePieza = "";

        if (!isActiveAndEnabled || !Configurado)
            return;

        LecturaValida = true;

        RaycastHit impacto;

        hazInterrumpido = Physics.Linecast(
            salidaHaz.position,
            llegadaHaz.position,
            out impacto,
            capasPiezas,
            QueryTriggerInteraction.Ignore
        );

        if (!hazInterrumpido)
            return;

        piezaDetectada = impacto.rigidbody;

        if (piezaDetectada != null)
            piezasVistas.Add(piezaDetectada);

        nombrePieza = piezaDetectada != null
            ? piezaDetectada.name
            : impacto.collider.name;
    }

    // El controlador llamara a este metodo al depositar la pieza.
    public bool RegistrarDeposito(Rigidbody pieza)
    {
        if (!isActiveAndEnabled || !Configurado || pieza == null || pieza.isKinematic)
            return false;

        // La pieza tuvo que ser detectada por este almacen.
        if (!piezasVistas.Contains(pieza))
            return false;

        // Una pieza solo puede contarse una vez en este almacen.
        if (!piezasContadas.Add(pieza))
            return false;

        piezasDepositadas++;

        Debug.Log(
            name + ": pieza depositada = " + pieza.name +
            ". Total = " + piezasDepositadas,
            this
        );

        return true;
    }

    internal void LiberarPiezaRetirada(Rigidbody pieza)
    {
        piezasVistas.Remove(pieza);
        piezasContadas.Remove(pieza);

        if (piezaDetectada == pieza)
            Leer();
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        LecturaValida = false;
        piezasVistas.Clear();
        hazInterrumpido = false;
        piezaDetectada = null;
        nombrePieza = "";
    }

    [SerializeField] private int bitPlc = 115;
    internal void ConfigurarEntrada(int bit) { bitPlc = bit; }
    protected override int BitHaz => bitPlc;
    protected override bool OcupacionLocal => hazInterrumpido;
}
