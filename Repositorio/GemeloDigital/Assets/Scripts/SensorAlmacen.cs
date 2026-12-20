using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Reconoce el paso por el haz de un almacén y registra el depósito de cada cuerpo admitido.
/// </summary>
/// <remarks>
/// Asignar extremos y capas. SecuenciaGrua configura %M115 para el primer almacén y %M116 para el
/// segundo. El haz incorpora la pieza a las observadas. RegistrarDeposito exige un cuerpo dinámico
/// visto previamente e impide sumarlo dos veces mientras permanece registrado.
/// </remarks>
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
                EtiquetasEstacion.Canal(bitPlc) + " | Asigná los extremos del haz y la capa de las piezas.",
                this
            );

            enabled = false;
        }
    }

    private void FixedUpdate()
    {
        Leer();
    }

    /// <summary>
    /// Actualiza el cuerpo que atraviesa el haz y recuerda su identidad para validar un posible
    /// depósito.
    /// </summary>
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
    /// <summary>
    /// Devuelve true únicamente al contar por primera vez una pieza dinámica observada por este
    /// haz.
    /// </summary>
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
            EtiquetasEstacion.Canal(bitPlc) + " | " + name + " | Pieza depositada = " + pieza.name +
            ". Total = " + piezasDepositadas,
            this
        );

        return true;
    }

    /// <summary>
    /// Elimina la identidad del cuerpo retirado sin decrementar el total acumulado de depósitos.
    /// </summary>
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
    /// <summary>
    /// Selecciona la marca de monitorización del almacén asignado por la grúa.
    /// </summary>
    internal void ConfigurarEntrada(int bit) { bitPlc = bit; }
    protected override int BitHaz => bitPlc;
    protected override bool OcupacionLocal => hazInterrumpido;
}
