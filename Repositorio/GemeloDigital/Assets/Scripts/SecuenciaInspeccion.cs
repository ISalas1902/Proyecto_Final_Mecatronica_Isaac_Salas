using UnityEngine;

/// <summary>
/// Conduce el brazo desde el portapiezas hasta la mesa y entrega la pieza inspeccionada a la banda
/// de salida.
/// </summary>
/// <remarks>
/// Montar junto a ControlPlataforma y MedicionesMesa. Enlazar la base, las posturas, la boquilla,
/// el desplazador y los sensores de salida y apoyo. Seguir el mismo Rigidbody durante la
/// transferencia. La grúa recibe la pieza después de confirmar el frenado y retirar el brazo.
/// </remarks>
[RequireComponent(typeof(ControlPlataforma))]
[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)]
public class SecuenciaInspeccion : MonoBehaviour
{
    /// <summary>
    /// Pasos del brazo y del transporte. El orden de varios valores interviene en las comparaciones
    /// de estado.
    /// </summary>
    private enum PasoRecogida
    {
        Espera,
        EsperandoBase1,
        EsperandoPostura2,
        BuscandoContacto,
        EsperandoRetraccion,
        PiezaRecogida,
        Alerta,
        VolviendoAMesa,
        SoltandoEnMesa,
        EsperandoApoyoEnMesa,
        PiezaEntregada,
        EsperandoInicioS2,
        BuscandoContactoMesa,
        RetraiendoDesdeMesa,
        PiezaListaParaSalida,
        EsperandoBaseSalida,
        EsperandoPosturaSalida,
        SoltandoEnBanda,
        EsperandoApoyoEnBanda,
        TransportandoPieza,
        ConfirmandoParada,
        PiezaEnSalida,
        GestionadaPorGrua
    }

    [SerializeField] private MovimientoDesplazador desplazadorAltura;
    [Header("Recogida del portapiezas")]
    [SerializeField] private ControlBandas bandaPortapiezas;
    [SerializeField] private SensorInductivo inductivoTope;
    [SerializeField] private ControlBaseSuccion baseBrazo;
    [SerializeField] private ControlPosturasBrazo posturasBrazo;
    [SerializeField] private ControlSuccion boquilla;
    [Min(0.1f)] [SerializeField] private float segundosMaximosPorPaso = 12f;
    [Min(1f)] [SerializeField] private float segundosMaximosInspeccion = 180f;
    [Header("Entrega a la banda de piezas")]
    [SerializeField] private ControlBandas bandaPiezas;
    [SerializeField] private ArrastreBanda arrastrePiezas;
    [SerializeField] private SensorParadaBanda sensorBandaPiezas;
    [SerializeField] private SensorApoyoBanda apoyoBandaPiezas;
    [Min(1f)] [SerializeField] private float segundosMaximosTransporte = 60f;
    [Min(0f)] [SerializeField] private float avanceTrasHaz = 0.1f;
    private float instanteDeteccionSalida = -1f;
    [Min(0.02f)] [SerializeField] private float segundosParadaEstable = 0.2f;
    [Min(0.001f)] [SerializeField] private float velocidadMaximaParada = 0.02f;
    [Min(0.001f)] [SerializeField] private float giroMaximoParada = 0.1f;
    [Header("Estado del ciclo")]
    [SerializeField] private Rigidbody piezaDelCiclo;
    [SerializeField] private PasoRecogida pasoRecogida = PasoRecogida.Espera;
    [SerializeField] private string alerta;
    [SerializeField] private bool bandaPiezasIniciada;
    [SerializeField] private bool apoyoConfirmadoEnBanda;
    [SerializeField] private bool retiradaBrazoOrdenada;
    [SerializeField] private bool baseRetornoOrdenada;
    [SerializeField] private bool piezaListaParaGrua;
    [SerializeField] private float tiempoParadaEstable;

    private ControlPlataforma mesa;
    private MedicionesMesa mediciones;
    private bool esperandoExtension;
    private float limitePaso;
    private const float VelocidadMaximaAlDepositar = 0.05f;

    private bool Automatica { get; set; }
    /// <summary>
    /// Habilita el seguimiento del brazo durante el ciclo coordinado.
    /// </summary>
    internal void ActivarAutomatico()
    {
        Automatica = true;
        if (mesa.EnReferenciaParaCarga) PrepararDesplazador();
    }
    private string etapaDetenida;
    public string Etapa => pasoRecogida == PasoRecogida.Alerta ? etapaDetenida : pasoRecogida.ToString();
    internal bool EnTransitoDeBanda => pasoRecogida == PasoRecogida.TransportandoPieza;
    internal float TiempoMaximoDeTransito => segundosMaximosTransporte;
    internal bool PerdidaPorTiempoDeTransito { get; private set; }
    internal float InstantePerdida { get; private set; }
    internal event System.Action<Rigidbody> TransitoIniciado;
    public bool EnInspeccion => pasoRecogida == PasoRecogida.PiezaEntregada;
    public ControlBaseSuccion BaseBrazo => baseBrazo;
    public ControlPosturasBrazo Posturas => posturasBrazo;
    public ControlSuccion Boquilla => boquilla;
    public MovimientoDesplazador Desplazador => desplazadorAltura;

    /// <summary>
    /// Comprueba que el brazo y el control general utilicen la misma banda y el mismo inductivo del
    /// tope.
    /// </summary>
    internal bool CoincideEntrada(SensorInductivo tope, ControlBandas cinta) =>
        tope == inductivoTope && cinta == bandaPortapiezas;

    /// <summary>
    /// Valida el montaje y las condiciones iniciales de la inspección antes de transferir la
    /// primera pieza.
    /// </summary>
    internal bool ListaParaAuto()
    {
        return bandaPiezas != null && !bandaPiezas.encendido && bandaPiezas.Motor.ConsignaValida &&
            !boquilla.vacioActivo && !boquilla.extender && !baseBrazo.irAPosicion2 &&
            !posturasBrazo.irAPosicion2 && !desplazadorAltura.extender && ValidarSalida();
    }

    public bool EsperandoPortapiezas => pasoRecogida == PasoRecogida.Espera;
    public Rigidbody PiezaDelCiclo => piezaDelCiclo;
    public bool PiezaListaParaSalida => pasoRecogida == PasoRecogida.PiezaListaParaSalida;
    public bool PiezaApoyadaEnBanda => apoyoBandaPiezas != null &&
        apoyoBandaPiezas.ContienePieza(piezaDelCiclo);
    public string Alerta => alerta;
    public bool GestionadaPorGrua => pasoRecogida == PasoRecogida.GestionadaPorGrua;
    public bool BandaPiezasDetenida => bandaPiezas != null &&
        bandaPiezas.isActiveAndEnabled && !bandaPiezas.encendido;
    public bool PiezaPresenteEnSalida => isActiveAndEnabled && BandaPiezasDetenida &&
        piezaDelCiclo != null && !piezaDelCiclo.isKinematic && BrazoRetiradoDeBanda &&
        sensorBandaPiezas != null && sensorBandaPiezas.isActiveAndEnabled &&
        sensorBandaPiezas.LecturaValida && sensorBandaPiezas.CuerpoDetectado == piezaDelCiclo &&
        PiezaApoyadaEnBanda;
    public bool PiezaListaParaGrua => piezaListaParaGrua &&
        pasoRecogida == PasoRecogida.PiezaEnSalida &&
        piezaDelCiclo != null && !piezaDelCiclo.isKinematic &&
        bandaPiezas != null && bandaPiezas.isActiveAndEnabled && !bandaPiezas.encendido &&
        sensorBandaPiezas != null && sensorBandaPiezas.isActiveAndEnabled &&
        sensorBandaPiezas.LecturaValida && sensorBandaPiezas.CuerpoDetectado == piezaDelCiclo &&
        apoyoBandaPiezas != null && apoyoBandaPiezas.ContienePieza(piezaDelCiclo) &&
        PiezaDetenida() && BrazoRetiradoDeBanda;
    public bool BaseEnSalida => baseBrazo != null && baseBrazo.isActiveAndEnabled &&
        baseBrazo.irAPosicion2 &&
        Vector3.Distance(baseBrazo.transform.localPosition, baseBrazo.posicion2) <= 0.001f &&
        Quaternion.Angle(baseBrazo.transform.localRotation,
            Quaternion.Euler(baseBrazo.rotacion2)) <= 0.1f;
    public bool BrazoRetiradoDeBanda => baseBrazo != null && posturasBrazo != null &&
        boquilla != null && baseBrazo.isActiveAndEnabled && posturasBrazo.isActiveAndEnabled &&
        boquilla.isActiveAndEnabled && baseBrazo.EnPosicion1 && posturasBrazo.EnPosicion1 &&
        boquilla.EstaRetraida && boquilla.PiezaActual == null;

    internal bool PuedeRearmar => isActiveAndEnabled && GestionadaPorGrua &&
        string.IsNullOrEmpty(alerta) && BrazoRetiradoDeBanda && BandaPiezasDetenida &&
        mesa.EtapaActual == ControlPlataforma.Etapa.Finalizado && desplazadorAltura.EstaRetraido;

    /// <summary>
    /// Descarta las referencias del ciclo terminado y prepara la mesa para recibir una pieza
    /// distinta.
    /// </summary>
    internal void RearmarTrasDeposito()
    {
        LimpiarDatosCiclo();
        esperandoExtension = false;
        mediciones.PrepararCiclo();
        CambiarPaso(PasoRecogida.Espera);
    }

    /// <summary>
    /// Desactiva la coordinación automática y restablece el paso de espera.
    /// </summary>
    internal void TerminarAutomatico()
    {
        Automatica = false;
        RearmarTrasDeposito();
    }

    private void Awake()
    {
        if (bandaPiezas != null) bandaPiezas.ConfigurarCinta(true);
        mesa = GetComponent<ControlPlataforma>();
        mediciones = GetComponent<MedicionesMesa>();
        LimpiarDatosCiclo();
    }

    private void LimpiarDatosCiclo()
    {
        piezaDelCiclo = null;
        alerta = "";
        bandaPiezasIniciada = false;
        instanteDeteccionSalida = -1f;
        apoyoConfirmadoEnBanda = false;
        PerdidaPorTiempoDeTransito = false;
        InstantePerdida = 0f;
        retiradaBrazoOrdenada = false;
        baseRetornoOrdenada = false;
        piezaListaParaGrua = false;
        tiempoParadaEstable = 0f;
    }

    private void OnEnable()
    {
        if (desplazadorAltura == null || bandaPortapiezas == null ||
            inductivoTope == null || baseBrazo == null || posturasBrazo == null ||
            boquilla == null || mediciones == null)
        {
            Debug.LogError("Faltan referencias en SecuenciaInspeccion.", this);
            enabled = false;
            return;
        }

        boquilla.ContactoValido += AlContactoDeBoquilla;
        mesa.ReferenciaDeCargaAlcanzada += PrepararDesplazador;
        if (mesa.EnReferenciaParaCarga)
            PrepararDesplazador();
    }

    private void OnDisable()
    {
        if (boquilla != null)
            boquilla.ContactoValido -= AlContactoDeBoquilla;
        if (mesa != null)
            mesa.ReferenciaDeCargaAlcanzada -= PrepararDesplazador;
        esperandoExtension = false;
        piezaListaParaGrua = false;
        if (bandaPiezasIniciada && bandaPiezas != null)
            bandaPiezas.Apagar();
    }

    /// <summary>
    /// Cuando la mesa encuentra su referencia, prepara el desplazador de S2 para medir la altura.
    /// </summary>
    private void PrepararDesplazador()
    {
        if (!Automatica) return;
        desplazadorAltura.Extender();
        esperandoExtension = true;
        Debug.Log(EtiquetasEstacion.Referencia + " | Orden de extender el desplazador de S2 · Altura.", this);
    }

    private void Update()
    {
        if (!Automatica) return;
        ActualizarRecogida();
        if (esperandoExtension && desplazadorAltura.EstaExtendido)
        {
            esperandoExtension = false;
            Debug.Log(EtiquetasEstacion.Altura + " | Desplazador extendido.", this);
        }
    }

    /// <summary>
    /// Avanza por las posturas del brazo, confirma el contacto y entrega a la mesa el cuerpo
    /// identificado.
    /// </summary>
    private void ActualizarRecogida()
    {
        if (pasoRecogida == PasoRecogida.Alerta || GestionadaPorGrua)
            return;

        if (mediciones == null || !mediciones.isActiveAndEnabled)
        {
            FallarRecogida("El componente MedicionesMesa debe estar activo.");
            return;
        }
        if (!string.IsNullOrEmpty(mediciones.Alerta))
        {
            FallarRecogida("Revisá las mediciones de la mesa. " + mediciones.Alerta);
            return;
        }

        if (pasoRecogida == PasoRecogida.PiezaListaParaSalida ||
            pasoRecogida >= PasoRecogida.EsperandoBaseSalida)
        {
            ActualizarEntregaBanda();
            return;
        }

        if (pasoRecogida == PasoRecogida.PiezaEntregada)
        {
            EsperarFinInspeccion();
            return;
        }

        if (pasoRecogida == PasoRecogida.BuscandoContactoMesa ||
            pasoRecogida == PasoRecogida.RetraiendoDesdeMesa)
        {
            RecogerDesdeMesa();
            return;
        }

        if (pasoRecogida == PasoRecogida.EsperandoInicioS2)
        {
            // La mesa acepta Continuar en FixedUpdate. Su estado cambia a Sensor2
            // al iniciar el recorrido, antes de llegar al ángulo del inductivo.
            if (mesa.isActiveAndEnabled && mesa.encendido && !mesa.EnReferenciaParaCarga)
                CambiarPaso(PasoRecogida.PiezaEntregada);
            else if (Time.time >= limitePaso)
                FallarRecogida("La pieza se entregó, pero la mesa no aceptó Continuar. Revisá si está encendida y sus sensores están activos.");
            return;
        }

        if (pasoRecogida == PasoRecogida.Espera)
        {
            var mando = ControlSecuencia.Actual;
            if (mando == null || !mesa.EnReferenciaParaCarga || bandaPortapiezas.encendido ||
                bandaPortapiezas.EnRetroceso || !mando.PermitirRecogida() ||
                !inductivoTope.MetalLocal) return;

            if (!ValidarSalida())
                return;

            if (boquilla.PiezaActual != null || !boquilla.EstaRetraida)
            {
                FallarRecogida("La boquilla debe comenzar vacía y retraída.");
                return;
            }

            mando.ComenzarRecogida();
            baseBrazo.IrAPosicion1();
            CambiarPaso(PasoRecogida.EsperandoBase1);
            return;
        }

        bool brazoSobreBandeja = pasoRecogida != PasoRecogida.SoltandoEnMesa &&
                                 pasoRecogida != PasoRecogida.EsperandoApoyoEnMesa;
        if (!mesa.EnReferenciaParaCarga || (brazoSobreBandeja && bandaPortapiezas.encendido))
        {
            FallarRecogida("La mesa o la banda arrancó antes de completar la entrega.");
            return;
        }
        if (piezaDelCiclo == null &&
            pasoRecogida != PasoRecogida.EsperandoBase1 &&
            pasoRecogida != PasoRecogida.EsperandoPostura2)
        {
            FallarRecogida("Se perdió la referencia al Rigidbody de la pieza del ciclo.");
            return;
        }
        if (Time.time >= limitePaso)
        {
            string motivo = pasoRecogida == PasoRecogida.EsperandoApoyoEnMesa
                ? "La pieza fue liberada y no se confirmó su apoyo sobre el disco giratorio. Revisá el collider que la sostiene."
                : "Se agotó el tiempo en " + pasoRecogida;
            FallarRecogida(motivo);
            return;
        }

        switch (pasoRecogida)
        {
            case PasoRecogida.EsperandoBase1:
                if (baseBrazo.EnPosicion1)
                {
                    posturasBrazo.IrAPosicion2();
                    CambiarPaso(PasoRecogida.EsperandoPostura2);
                }
                break;

            case PasoRecogida.EsperandoPostura2:
                if (!posturasBrazo.EnPosicion2)
                    break;
                if (boquilla.IntentarExtenderDetectando(out Rigidbody detectada))
                {
                    piezaDelCiclo = detectada;
                    Debug.Log("Pieza detectada en la posición izquierda: " + piezaDelCiclo.name, this);
                    CambiarPaso(PasoRecogida.BuscandoContacto);
                }
                else
                    FallarRecogida(boquilla.ErrorExtension);
                break;

            case PasoRecogida.BuscandoContacto:
                if (!string.IsNullOrEmpty(boquilla.ErrorExtension))
                    FallarRecogida(boquilla.ErrorExtension);
                break;

            case PasoRecogida.EsperandoRetraccion:
                if (ComprobarSujecion() && boquilla.EstaRetraida)
                    CambiarPaso(PasoRecogida.PiezaRecogida);
                break;

            case PasoRecogida.PiezaRecogida:
                if (ComprobarSujecion())
                {
                    if (!mediciones.RegistrarPieza(piezaDelCiclo))
                    {
                        FallarRecogida("No se pudo vincular la pieza sujeta con las mediciones de esta mesa.");
                        return;
                    }
                    posturasBrazo.IrAPosicion1();
                    CambiarPaso(PasoRecogida.VolviendoAMesa);
                }
                break;

            case PasoRecogida.VolviendoAMesa:
                if (ComprobarSujecion() && posturasBrazo.EnPosicion1 && boquilla.EstaRetraida)
                    CambiarPaso(PasoRecogida.SoltandoEnMesa);
                break;

            case PasoRecogida.SoltandoEnMesa:
                // La boquilla ya tuvo un LateUpdate para llevar el cuerpo a la postura final.
                if (ComprobarSujecion() && posturasBrazo.EnPosicion1 && boquilla.EstaRetraida)
                {
                    boquilla.Soltar();
                    CambiarPaso(PasoRecogida.EsperandoApoyoEnMesa);
                }
                break;
        }
    }

    /// <summary>
    /// Supervisa el plazo del recorrido y comprueba la retracción antes de recuperar la pieza.
    /// </summary>
    private void EsperarFinInspeccion()
    {
        if (piezaDelCiclo == null || mediciones.PiezaDelCiclo != piezaDelCiclo)
        {
            FallarRecogida("Se perdió la identidad de la pieza durante la inspección.");
            return;
        }
        if (!mesa.isActiveAndEnabled || !mesa.encendido)
        {
            FallarRecogida("La mesa se apagó durante la inspección.");
            return;
        }
        if (Time.time >= limitePaso)
        {
            FallarRecogida("La mesa agotó el tiempo para terminar el recorrido.");
            return;
        }
        if (mesa.EtapaActual != ControlPlataforma.Etapa.Finalizado)
            return;

        if (!mediciones.InspeccionCompletada || !desplazadorAltura.EstaRetraido ||
            !baseBrazo.EnPosicion1 || !posturasBrazo.EnPosicion1)
        {
            FallarRecogida("El recorrido terminó, pero falta confirmar mediciones, desplazador retraído o postura de recogida en mesa.");
            return;
        }

        if (boquilla.IntentarExtenderHacia(piezaDelCiclo))
            CambiarPaso(PasoRecogida.BuscandoContactoMesa);
        else
            FallarRecogida(boquilla.ErrorExtension);
    }

    private void RecogerDesdeMesa()
    {
        if (!mesa.isActiveAndEnabled || !mesa.encendido ||
            mesa.EtapaActual != ControlPlataforma.Etapa.Finalizado ||
            !baseBrazo.EnPosicion1 || !posturasBrazo.EnPosicion1)
        {
            FallarRecogida("La mesa y el brazo deben permanecer en la posición final durante la recogida.");
            return;
        }
        if (piezaDelCiclo == null || mediciones.PiezaDelCiclo != piezaDelCiclo ||
            Time.time >= limitePaso)
        {
            FallarRecogida("La recogida desde mesa perdió su pieza o agotó el tiempo de espera.");
            return;
        }
        if (!string.IsNullOrEmpty(boquilla.ErrorExtension))
        {
            FallarRecogida(boquilla.ErrorExtension);
            return;
        }
        if (pasoRecogida == PasoRecogida.RetraiendoDesdeMesa && ComprobarSujecion())
        {
            // Sujetar ocurre en LateUpdate; aquí se comprueba la sujeción real.
            if (!bandaPiezasIniciada && !IniciarBandaPiezas())
                return;
            if (boquilla.EstaRetraida)
            {
                CambiarPaso(PasoRecogida.PiezaListaParaSalida);
                Debug.Log("Pieza inspeccionada sujeta y retraída: " + piezaDelCiclo.name, this);
            }
        }
    }

    /// <summary>
    /// Verifica la banda de piezas, su arrastre, el haz final y la superficie de apoyo.
    /// </summary>
    private bool ValidarSalida()
    {
        if (bandaPiezas == null || arrastrePiezas == null || sensorBandaPiezas == null ||
            apoyoBandaPiezas == null || !bandaPiezas.isActiveAndEnabled ||
            !arrastrePiezas.isActiveAndEnabled || !sensorBandaPiezas.isActiveAndEnabled ||
            !sensorBandaPiezas.Configurado || !apoyoBandaPiezas.isActiveAndEnabled ||
            !apoyoBandaPiezas.Configurado)
        {
            FallarRecogida("Asigná y activá la banda de piezas, su arrastre, su emisor-receptor y su sensor de apoyo.");
            return false;
        }
        if (bandaPiezas == bandaPortapiezas || arrastrePiezas.controlBandas != bandaPiezas ||
            arrastrePiezas.GetComponent<Rigidbody>() != apoyoBandaPiezas.superficie.attachedRigidbody ||
            arrastrePiezas.velocidad <= 0f || arrastrePiezas.direccionMundo.sqrMagnitude < 0.000001f)
        {
            FallarRecogida("Revisá la banda de salida: debe ser distinta de la del portapiezas, y su arrastre y apoyo deben corresponder a esa misma cinta.");
            return false;
        }
        if (baseBrazo == null || posturasBrazo == null || boquilla == null ||
            !baseBrazo.isActiveAndEnabled || !posturasBrazo.isActiveAndEnabled ||
            !boquilla.isActiveAndEnabled)
        {
            FallarRecogida("Los controles de la base, posturas y boquilla deben estar activos.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Actualiza la lectura de la banda y comprueba la disponibilidad del haz de salida.
    /// </summary>
    internal bool ConfirmarHazDeSalidaLibre()
    {
        if (sensorBandaPiezas == null) return false;
        sensorBandaPiezas.ActualizarLectura();
        return sensorBandaPiezas.LecturaValida && !sensorBandaPiezas.HazInterrumpido;
    }

    private bool IniciarBandaPiezas()
    {
        if (!ValidarSalida())
            return false;
        if (!ConfirmarHazDeSalidaLibre())
        {
            FallarRecogida(EtiquetasEstacion.Salida + " | La salida de la banda de piezas debe comenzar con el haz libre y una lectura válida.");
            return false;
        }
        bandaPiezas.Avanzar();
        bandaPiezasIniciada = true;
        Debug.Log("Pieza sujeta desde la mesa. Banda de piezas encendida.", this);
        return true;
    }

    // Se ejecuta antes del arrastre para ordenar la parada en el paso de física.
    private void FixedUpdate()
    {
        if (!Automatica) return;
        if (GestionadaPorGrua)
        {
            // La grúa pasa a supervisar la pieza; el haz puede liberarse al elevarla.
            if (bandaPiezas != null)
                bandaPiezas.Apagar();
            return;
        }
        if (!bandaPiezasIniciada || pasoRecogida == PasoRecogida.Alerta)
            return;
        if (!ValidarSalida())
            return;

        sensorBandaPiezas.ActualizarLectura();
        if (!sensorBandaPiezas.LecturaValida)
        {
            FallarRecogida(EtiquetasEstacion.Salida + " | Se perdió la lectura del emisor-receptor de salida.");
            return;
        }
        if (!sensorBandaPiezas.HazInterrumpido)
        {
            if (instanteDeteccionSalida >= 0f || pasoRecogida == PasoRecogida.ConfirmandoParada ||
                pasoRecogida == PasoRecogida.PiezaEnSalida)
                FallarRecogida(EtiquetasEstacion.Salida + " | La pieza salió del haz antes de confirmar la parada. Revisá velocidad, fricción y posición del sensor de salida.");
            return;
        }

        if (piezaDelCiclo == null || sensorBandaPiezas.CuerpoDetectado != piezaDelCiclo)
        {
            FallarRecogida(EtiquetasEstacion.Salida + " | El emisor-receptor de salida detectó un objeto distinto de la pieza del ciclo.");
            return;
        }
        if (piezaDelCiclo.isKinematic || boquilla.PiezaActual != null ||
            (pasoRecogida != PasoRecogida.EsperandoApoyoEnBanda &&
             pasoRecogida != PasoRecogida.TransportandoPieza &&
             pasoRecogida != PasoRecogida.ConfirmandoParada &&
             pasoRecogida != PasoRecogida.PiezaEnSalida))
        {
            FallarRecogida(EtiquetasEstacion.Salida + " | El haz de salida se interrumpió antes de liberar la pieza en la banda. Revisá la posición del haz y la postura de entrega.");
            return;
        }
        if (pasoRecogida != PasoRecogida.ConfirmandoParada &&
            pasoRecogida != PasoRecogida.PiezaEnSalida)
        {
            if (instanteDeteccionSalida < 0f)
                instanteDeteccionSalida = Time.time;
            if (Time.time - instanteDeteccionSalida < Mathf.Max(0f, avanceTrasHaz))
                return;

            bandaPiezas.Apagar();
            tiempoParadaEstable = 0f;
            CambiarPaso(PasoRecogida.ConfirmandoParada);
            Debug.Log(EtiquetasEstacion.Salida + " | Pieza del ciclo detectada en salida. Banda apagada. Esperando la parada y la retirada del brazo.", this);
        }
    }

    private void ActualizarEntregaBanda()
    {
        if (!ValidarSalida())
            return;
        if (EnTransitoDeBanda)
        {
            if (mesa.EtapaActual != ControlPlataforma.Etapa.Finalizado || !bandaPiezas.encendido)
                FallarRecogida("La mesa o la banda cambió de estado antes de la detección de salida.");
            else if (boquilla.PiezaActual != null ||
                (piezaDelCiclo != null && piezaDelCiclo.gameObject.activeInHierarchy &&
                (piezaDelCiclo.isKinematic || mediciones.PiezaDelCiclo != piezaDelCiclo)))
                FallarRecogida("La pieza en tránsito cambió de identidad o volvió a quedar sujeta.");
            else if (Time.time >= limitePaso)
            {
                PerdidaPorTiempoDeTransito = true;
                InstantePerdida = Time.time;
                FallarRecogida(EtiquetasEstacion.Salida + " | Pérdida de pieza en la banda: venció el tiempo de tránsito sin detección en el haz final.");
            }
            else RetirarBrazoDeBanda();
            return;
        }
        if (piezaDelCiclo == null || mediciones.PiezaDelCiclo != piezaDelCiclo ||
            mesa.EtapaActual != ControlPlataforma.Etapa.Finalizado)
        {
            FallarRecogida("La entrega perdió la pieza del ciclo o la mesa dejó su posición final.");
            return;
        }
        if (pasoRecogida != PasoRecogida.PiezaEnSalida && Time.time >= limitePaso)
        {
            FallarRecogida("Se agotó el tiempo de salida en " + pasoRecogida +
                ". Revisá el apoyo, el arrastre y el emisor-receptor.");
            return;
        }

        bool transportadaPorBrazo = pasoRecogida == PasoRecogida.PiezaListaParaSalida ||
            pasoRecogida == PasoRecogida.EsperandoBaseSalida ||
            pasoRecogida == PasoRecogida.EsperandoPosturaSalida ||
            pasoRecogida == PasoRecogida.SoltandoEnBanda;
        if (transportadaPorBrazo && (boquilla.PiezaActual != piezaDelCiclo ||
            !boquilla.vacioActivo || !boquilla.EstaRetraida || !piezaDelCiclo.isKinematic))
        {
            FallarRecogida("La pieza debe permanecer sujeta y la boquilla retraída durante el traslado a la banda.");
            return;
        }
        if (!transportadaPorBrazo && (boquilla.PiezaActual != null || piezaDelCiclo.isKinematic))
        {
            FallarRecogida("La pieza entregada debe estar libre de la ventosa y tener física dinámica.");
            return;
        }

        switch (pasoRecogida)
        {
            case PasoRecogida.PiezaListaParaSalida:
                baseBrazo.IrAPosicion2();
                CambiarPaso(PasoRecogida.EsperandoBaseSalida);
                break;

            case PasoRecogida.EsperandoBaseSalida:
                if (BaseEnSalida)
                {
                    posturasBrazo.IrAPosicion2();
                    CambiarPaso(PasoRecogida.EsperandoPosturaSalida);
                }
                break;

            case PasoRecogida.EsperandoPosturaSalida:
                if (BaseEnSalida && posturasBrazo.EnPosicion2)
                    CambiarPaso(PasoRecogida.SoltandoEnBanda);
                break;

            case PasoRecogida.SoltandoEnBanda:
                if (!BaseEnSalida || !posturasBrazo.EnPosicion2)
                {
                    FallarRecogida("El brazo abandonó la postura de entrega antes de soltar.");
                    return;
                }
                // Un LateUpdate completo ha llevado la pieza a la postura de entrega.
                boquilla.Soltar();
                CambiarPaso(PasoRecogida.EsperandoApoyoEnBanda);
                Debug.Log("Pieza liberada sobre la banda de piezas.", this);
                break;

            case PasoRecogida.EsperandoApoyoEnBanda:
                if (ConfirmarApoyoEnBanda())
                {
                    CambiarPaso(PasoRecogida.TransportandoPieza);
                    TransitoIniciado?.Invoke(piezaDelCiclo);
                }
                break;

            case PasoRecogida.ConfirmandoParada:
                bandaPiezas.Apagar();
                if (!ConfirmarApoyoEnBanda())
                {
                    tiempoParadaEstable = 0f;
                    break;
                }
                RetirarBrazoDeBanda();
                if (!PiezaDetenida() || !BrazoRetiradoDeBanda ||
                    !apoyoBandaPiezas.ContienePieza(piezaDelCiclo) ||
                    !sensorBandaPiezas.LecturaValida ||
                    sensorBandaPiezas.CuerpoDetectado != piezaDelCiclo)
                {
                    tiempoParadaEstable = 0f;
                    break;
                }
                tiempoParadaEstable += Time.deltaTime;
                if (tiempoParadaEstable >= segundosParadaEstable)
                {
                    piezaListaParaGrua = true;
                    CambiarPaso(PasoRecogida.PiezaEnSalida);
                    Debug.Log(EtiquetasEstacion.Salida + " | Pieza detenida en salida y brazo retirado. Lista para la grúa: " + piezaDelCiclo.name, this);
                }
                break;

            case PasoRecogida.PiezaEnSalida:
                bandaPiezas.Apagar();
                if (!PiezaListaParaGrua)
                    FallarRecogida("La pieza dejó de estar preparada en la salida antes de entregarla a la grúa.");
                break;
        }
    }

    private bool ConfirmarApoyoEnBanda()
    {
        if (!apoyoBandaPiezas.ContienePieza(piezaDelCiclo))
            return false;
        if (!apoyoConfirmadoEnBanda)
        {
            apoyoConfirmadoEnBanda = true;
            Debug.Log("Apoyo de la pieza confirmado en la banda.", this);
        }
        if (!retiradaBrazoOrdenada)
        {
            posturasBrazo.IrAPosicion1();
            retiradaBrazoOrdenada = true;
        }
        return true;
    }

    private void RetirarBrazoDeBanda()
    {
        if (retiradaBrazoOrdenada && !baseRetornoOrdenada &&
            posturasBrazo.EnPosicion1 && boquilla.EstaRetraida && boquilla.PiezaActual == null)
        {
            baseBrazo.IrAPosicion1();
            baseRetornoOrdenada = true;
        }
    }

    private bool PiezaDetenida()
    {
        return piezaDelCiclo != null &&
            piezaDelCiclo.velocity.sqrMagnitude <= velocidadMaximaParada * velocidadMaximaParada &&
            piezaDelCiclo.angularVelocity.sqrMagnitude <= giroMaximoParada * giroMaximoParada;
    }

    private bool ComprobarSujecion()
    {
        if (boquilla.PiezaActual == piezaDelCiclo && boquilla.vacioActivo && baseBrazo.EnPosicion1)
            return true;
        FallarRecogida("Revisá la sujeción de la pieza del ciclo y la posición 1 de la base.");
        return false;
    }

    private void AlContactoDeBoquilla(Rigidbody candidata)
    {
        if (pasoRecogida != PasoRecogida.BuscandoContacto &&
            pasoRecogida != PasoRecogida.BuscandoContactoMesa)
            return;
        if (candidata != piezaDelCiclo)
        {
            FallarRecogida("La boquilla tocó otra pieza: " + candidata.name);
            return;
        }
        boquilla.vacioActivo = true;
        CambiarPaso(pasoRecogida == PasoRecogida.BuscandoContactoMesa
            ? PasoRecogida.RetraiendoDesdeMesa
            : PasoRecogida.EsperandoRetraccion);
    }

    private void OnCollisionEnter(Collision contacto)
    {
        RegistrarApoyo(contacto);
    }

    private void OnCollisionStay(Collision contacto)
    {
        RegistrarApoyo(contacto);
    }

    private void RegistrarApoyo(Collision contacto)
    {
        if (!isActiveAndEnabled || pasoRecogida != PasoRecogida.EsperandoApoyoEnMesa ||
            piezaDelCiclo == null || contacto.rigidbody != piezaDelCiclo)
            return;
        if (!mesa.isActiveAndEnabled || !mesa.EnReferenciaParaCarga ||
            boquilla.PiezaActual != null || !boquilla.EstaRetraida ||
            !baseBrazo.EnPosicion1 || !posturasBrazo.EnPosicion1 || piezaDelCiclo.isKinematic ||
            piezaDelCiclo.velocity.sqrMagnitude > VelocidadMaximaAlDepositar * VelocidadMaximaAlDepositar)
            return;

        // El disco es horizontal. Un roce con la pared lateral del alojamiento
        // no confirma que la pieza esté apoyada por debajo de su centro.
        float centroY = piezaDelCiclo.worldCenterOfMass.y;
        for (int i = 0; i < contacto.contactCount; i++)
        {
            ContactPoint punto = contacto.GetContact(i);
            if (punto.point.y < centroY && Mathf.Abs(punto.normal.y) >= 0.7f)
            {
                // Cambiar de estado primero evita enviar una segunda orden por OnCollisionStay.
                CambiarPaso(PasoRecogida.EsperandoInicioS2);
                bandaPortapiezas.Retroceder();
                Debug.Log("Pieza apoyada. Avance desde la referencia hasta " + EtiquetasEstacion.Material + " en " + mesa.name +
                          " (ID " + mesa.GetInstanceID() + ").", mesa);
                mesa.Continuar();
                return;
            }
        }
    }

    /// <summary>
    /// Solo cede la pieza detenida, apoyada e identificada con el brazo fuera de la zona de
    /// recogida.
    /// </summary>
    public bool IntentarEntregarControlAGrua(out Rigidbody pieza)
    {
        pieza = null;
        if (!isActiveAndEnabled || !PiezaListaParaGrua || !string.IsNullOrEmpty(alerta))
            return false;
        pieza = piezaDelCiclo;
        piezaListaParaGrua = false;
        bandaPiezas.Apagar();
        CambiarPaso(PasoRecogida.GestionadaPorGrua);
        Debug.Log("Control de la pieza entregado a la grúa: " + pieza.name, this);
        return true;
    }

    /// <summary>
    /// Propaga al brazo la incidencia de recepción si todavía no está en alerta.
    /// </summary>
    internal void NotificarFalloEntrada(string motivo)
    {
        if (pasoRecogida != PasoRecogida.Alerta) FallarRecogida(motivo);
    }

    /// <summary>
    /// Conserva el origen de la incidencia al propagar al brazo el fallo de la grúa.
    /// </summary>
    public void NotificarFalloGrua(string motivo)
    {
        if (pasoRecogida != PasoRecogida.Alerta)
            FallarRecogida("Grúa: " + motivo);
    }

    /// <summary>
    /// Actualiza el paso interno y registra la transición con la nomenclatura del operador.
    /// </summary>
    private void CambiarPaso(PasoRecogida nuevoPaso)
    {
        pasoRecogida = nuevoPaso;
        limitePaso = Time.time + (nuevoPaso == PasoRecogida.PiezaEntregada
            ? segundosMaximosInspeccion : nuevoPaso == PasoRecogida.TransportandoPieza
            ? segundosMaximosTransporte : segundosMaximosPorPaso);
        Debug.Log("Recogida del brazo | " + EtiquetasEstacion.Etapa(nuevoPaso.ToString()), this);
    }

    /// <summary>
    /// Guarda la etapa en la que se interrumpió el proceso y detiene los movimientos asociados.
    /// </summary>
    private void FallarRecogida(string motivo)
    {
        etapaDetenida = (mediciones != null && !string.IsNullOrEmpty(mediciones.Alerta) && mesa != null)
            ? mesa.EtapaActual.ToString() : pasoRecogida.ToString();
        // La alerta de MedicionesMesa ya identifica la parada. Mantener el enum en el historial.
        alerta = (mediciones != null && !string.IsNullOrEmpty(mediciones.Alerta) && mesa != null
            ? "Mesa" : EtiquetasEstacion.Etapa(etapaDetenida)) + ": " + motivo;
        pasoRecogida = PasoRecogida.Alerta;
        piezaListaParaGrua = false;
        if (bandaPiezas != null)
            bandaPiezas.Apagar();
        if (bandaPortapiezas != null)
            bandaPortapiezas.Apagar();
        if (mesa != null)
            mesa.Apagar();
        if (bandaPiezasIniciada)
        {
            if (baseBrazo != null)
                baseBrazo.enabled = false;
            if (posturasBrazo != null)
                posturasBrazo.enabled = false;
        }
        if (boquilla != null && boquilla.PiezaActual == null)
        {
            boquilla.extender = false;
            boquilla.vacioActivo = false;
        }
        Debug.LogError("Recogida detenida. " + EtiquetasEstacion.Mostrar(motivo), this);
    }
}
