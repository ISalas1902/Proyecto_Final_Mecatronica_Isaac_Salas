using UnityEngine;

public class ControlSecuencia : MonoBehaviour
{
    [Header("Sensores del portapiezas")]
    [SerializeField] private SensorFotoelectrico sensorEntrada;
    [SerializeField] private SensorInductivo sensorInductivo;

    [Header("Actuadores del portapiezas")]
    [SerializeField] private ControlBandas banda;
    [SerializeField] private ControlPiston piston;

    [Header("Salida del portapiezas")]
    [SerializeField, Min(0.02f)] private float segundosHazLibre = 0.15f;

    [Header("Mesa de sensores")]
    [SerializeField] private ControlPlataforma mesa;

    [Header("Ciclo continuo (opcional)")]
    [SerializeField] private bool cicloContinuo;
    [SerializeField] private Rigidbody portapiezas;
    [SerializeField] private Transform posicionCargaPortapiezas;
    [SerializeField] private Transform posicionCargaPieza;
    [SerializeField] private Rigidbody[] prefabsPiezas;
    [SerializeField, Min(1f)] private float segundosMaximosTrasladoPortapiezas = 45f;

    public static ControlSecuencia Actual { get; private set; }
    public static bool EnAutomatico => Actual != null && Actual.SistemaIniciado;
    public ControlPlataforma Mesa => mesa;
    public ControlBandas Banda => banda;
    public ControlPiston Piston => piston;
    internal void DesactivarRecargaParaPrueba() => cicloContinuo = false;
    internal event System.Action AntesDeRecargar;
    internal event System.Action<Rigidbody, Rigidbody> PiezaRecargada;

    internal bool MontajeDeLoteValido(Rigidbody bandeja)
    {
        return portapiezas == bandeja && posicionCargaPortapiezas != null && posicionCargaPieza != null &&
            !posicionCargaPortapiezas.IsChildOf(bandeja.transform) && !posicionCargaPieza.IsChildOf(bandeja.transform);
    }

    internal void PrepararLoteDePrueba(Rigidbody[] siguientes)
    {
        cicloContinuo = true;
        indicePieza = 0;
        prefabsPiezas = siguientes;
    }

    // El ejecutor llama a este método después de registrar el resultado, antes de descargar la escena.
    internal void TerminarPruebaLocal()
    {
        if (!conPlc) sistemaIniciado = false;
    }
    private bool vigilandoManual, sentidoManual, vioHazManual;
    private float inicioManual;
    private LectorModbusM100 enlaceDelCiclo;
    private bool conPlc, cerrando;
    private SecuenciaInspeccion inspeccion;
    private SecuenciaGrua grua;
    private bool recargaHabilitada;
    private bool recibiendo;
    private bool portapiezasDevuelto;
    private bool pausaSolicitada;
    private bool finRegistrado;
    private int indicePieza;
    private float inicioCiclo;
    private float inicioRetorno = -1f;

    public bool CicloContinuoActivo => recargaHabilitada;
    public bool PausaSolicitada => pausaSolicitada;
    public bool EnPausa => pausaSolicitada && finRegistrado;
    public int CiclosCompletados { get; private set; }
    public float SegundosUltimoCiclo { get; private set; }
    public string AvisoInicio { get; private set; }
    public string Alerta { get; private set; }

    public void SolicitarPausa(bool pausar)
    {
        if (sistemaIniciado && recargaHabilitada)
            pausaSolicitada = pausar;
    }

    public bool PuedeVolverAManual => sistemaIniciado && finRegistrado && (!recargaHabilitada || EnPausa) &&
        string.IsNullOrEmpty(Alerta) && inspeccion != null && inspeccion.PuedeRearmar &&
        grua != null && grua.PuedeRearmar && (!conPlc || (enlaceDelCiclo != null &&
        enlaceDelCiclo.Lista && !enlaceDelCiclo.MovimientosPendientes));

    public void VolverAManual()
    {
        if (!PuedeVolverAManual) return;
        inspeccion.TerminarAutomatico();
        grua.TerminarAutomatico();
        mesa.DejarEnReposo();
        sistemaIniciado = recargaHabilitada = pausaSolicitada = finRegistrado = false;
        conPlc = false;
        enlaceDelCiclo = null;
        ReiniciarLecturaSalida();
    }

    private bool hazOcupadoEnRetorno;
    private float inicioHazLibre = -1f;

    private bool sistemaIniciado;
    public bool SistemaIniciado => sistemaIniciado;
    public string Etapa
    {
        get
        {
            if (!sistemaIniciado) return "Manual";
            if (EnPausa) return "Pausa entre ciclos";
            if (recibiendo) return "Entrada del portapiezas";
            if (inspeccion != null && !string.IsNullOrEmpty(inspeccion.Alerta) &&
                (grua == null || grua.Etapa == SecuenciaGrua.EstadoGrua.EsperandoPieza ||
                 grua.EtapaVisible == "EsperandoPieza")) return inspeccion.Etapa;
            if (grua != null && grua.Etapa != SecuenciaGrua.EstadoGrua.EsperandoPieza)
                return grua.EtapaVisible;
            if (inspeccion != null && mesa != null && inspeccion.EnInspeccion)
                return mesa.EtapaActual.ToString();
            return inspeccion != null ? inspeccion.Etapa : "En marcha";
        }
    }

    private void Awake()
    {
        Actual = this;
        if (banda != null) banda.ConfigurarCinta(false);
        if (sensorInductivo != null) sensorInductivo.ConfigurarEntrada(100);
    }

    private void OnDestroy() { if (Actual == this) Actual = null; }

    public void IniciarSistema()
    {
        if (!Application.isPlaying || sistemaIniciado)
            return;

        AvisoInicio = null;
        if (banda != null && banda.encendido)
        {
            AvisoInicio = "Apaga la banda antes de iniciar el ciclo.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }

        if (banda == null || piston == null || mesa == null ||
            sensorEntrada == null || sensorInductivo == null)
        {
            AvisoInicio = "Faltan referencias en ControlSecuencia.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }

        inspeccion = mesa.GetComponent<SecuenciaInspeccion>();
        grua = GetComponent<SecuenciaGrua>();

        MedicionesMesa mediciones =
            mesa.GetComponent<MedicionesMesa>();

        if (!isActiveAndEnabled || !banda.isActiveAndEnabled ||
            !piston.isActiveAndEnabled || !mesa.isActiveAndEnabled ||
            !sensorEntrada.isActiveAndEnabled ||
            !sensorInductivo.isActiveAndEnabled ||
            inspeccion == null || !inspeccion.isActiveAndEnabled ||
            mediciones == null || !mediciones.isActiveAndEnabled)
        {
            AvisoInicio = "Revisá los componentes activos de entrada, brazo y mesa.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }

        if (!inspeccion.EsperandoPortapiezas ||
            (mesa.EtapaActual != ControlPlataforma.Etapa.Reposo &&
             mesa.EtapaActual != ControlPlataforma.Etapa.EnReferencia))
        {
            AvisoInicio = "La secuencia ya avanzó. Iniciá esta prueba desde una nueva ejecución de Play.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }

        if (cicloContinuo && !ValidarRecarga())
        {
            AvisoInicio = "Para el ciclo continuo, asigná la grúa, el Rigidbody dinámico del portapiezas, las dos marcas de carga fijas y los prefabs con Rigidbody.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }

        enlaceDelCiclo = LectorModbusM100.Actual;
        conPlc = enlaceDelCiclo != null && enlaceDelCiclo.UsarPlc;
        if (conPlc && (!enlaceDelCiclo.Lista || enlaceDelCiclo.MovimientosPendientes))
        {
            AvisoInicio = "Espera la conexión y el fin de las pruebas manuales.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }
        if (piston.subir || !mesa.SensoresConfigurados || mesa.PruebaActiva || !mesa.Motor.ConsignaValida ||
            !inspeccion.ListaParaAuto() || grua == null || !grua.ListaParaAuto())
        {
            AvisoInicio = "Revisa el montaje, las consignas y las órdenes manuales. La grúa debe estar vacía y en reposo.";
            Debug.LogWarning(AvisoInicio, this);
            return;
        }
        inspeccion.ActivarAutomatico();
        recargaHabilitada = cicloContinuo;
        sistemaIniciado = true;
        mediciones.ActivarAvanceAutomatico();
        IniciarEntrada();
        Debug.Log("Sistema iniciado desde ControlSistema.", this);
    }

    private void IniciarEntrada()
    {
        inicioCiclo = Time.time;
        inicioRetorno = -1f;
        recibiendo = true;
        portapiezasDevuelto = false;
        finRegistrado = false;
        banda.Avanzar();

        // Atender también una bandeja que ya esté frente a los sensores.
        if (BandejaDetectada())
            ProcesarDeteccionMetal(true);
        else
            ProcesarHazEntrada(sensorEntrada.HazInterrumpido);
    }

    private void OnEnable()
    {
        if (sensorEntrada == null || sensorInductivo == null ||
            banda == null || piston == null || mesa == null)
        {
            Debug.LogError(
                "Asigná los dos sensores, la banda, el pistón y la mesa en ControlSecuencia.",
                this
            );

            enabled = false;
            return;
        }

        sensorEntrada.HazCambiado += ProcesarHazEntrada;
        sensorInductivo.DeteccionCambiada += ProcesarDeteccionMetal;

        // Si ya hay una bandeja en posición, la parada tiene prioridad.
        if (BandejaDetectada())
            ProcesarDeteccionMetal(true);
        else
            ProcesarHazEntrada(sensorEntrada.HazInterrumpido);
    }

    private void OnApplicationQuit() { cerrando = true; }

    private void OnDisable()
    {
        if (sensorEntrada != null) sensorEntrada.HazCambiado -= ProcesarHazEntrada;
        if (sensorInductivo != null) sensorInductivo.DeteccionCambiada -= ProcesarDeteccionMetal;
        if (!cerrando && sistemaIniciado && string.IsNullOrEmpty(Alerta)) Fallar("Control Sistema desactivado durante el ciclo.");
        ReiniciarLecturaSalida();
    }

    private void ProcesarHazEntrada(bool hazInterrumpido)
    {

        if (!sistemaIniciado || !recibiendo)
            return;

        if (!hazInterrumpido || banda.EnRetroceso || BandejaDetectada())
            return;

        piston.Subir();
        Debug.Log("Entrada de bandeja. Orden de subir el pistón.", this);
    }

    private bool BandejaDetectada() => sensorInductivo != null && sensorInductivo.DetectandoMetal;

    private void ProcesarDeteccionMetal(bool hayMetal)
    {

        if (!sistemaIniciado || !recibiendo)
            return;

        if (!hayMetal || banda.EnRetroceso)
            return;

        ConfirmarLlegada();
    }

    private void ConfirmarLlegada()
    {
        recibiendo = false;
        banda.Apagar();
        piston.Bajar();
        mesa.Encender();

        Debug.Log(
            "Portapiezas en posición. Banda apagada, pistón bajando y mesa habilitada.",
            this
        );
    }

    private void FixedUpdate()
    {
        if (!sistemaIniciado)
        {
            SupervisarBandaManual();
            return;
        }

        if (!string.IsNullOrEmpty(Alerta)) return;
        if (conPlc && (enlaceDelCiclo == null || !enlaceDelCiclo.Lista))
        {
            Fallar(enlaceDelCiclo != null ? enlaceDelCiclo.Estado : "Se perdió la conexión configurada para este ciclo.");
            return;
        }
        if (!string.IsNullOrEmpty(inspeccion.Alerta))
        {
            Fallar(inspeccion.Alerta);
            return;
        }
        if (recibiendo)
        {
            if (BandejaDetectada()) ConfirmarLlegada();
            else if (Time.fixedTime - inicioCiclo >= segundosMaximosTrasladoPortapiezas)
                Fallar("La bandeja no llegó al inductivo de entrada.");
        }
        VigilarRetorno();

        if (!string.IsNullOrEmpty(Alerta) || grua == null ||
            !grua.CicloTerminado || !portapiezasDevuelto || (conPlc && enlaceDelCiclo.MovimientosPendientes))
            return;

        if (!finRegistrado)
        {
            finRegistrado = true;
            CiclosCompletados++;
            SegundosUltimoCiclo = Time.fixedTime - inicioCiclo;
            Debug.Log("Ciclo " + CiclosCompletados + " | " +
                SegundosUltimoCiclo.ToString("F2") + " s | " + grua.AlmacenAsignado, this);
        }

        if (recargaHabilitada && !pausaSolicitada && !BandejaDetectada() && !sensorEntrada.HazInterrumpido)
            Recargar();
    }

    private void SupervisarBandaManual()
    {
        if (!banda.encendido) { vigilandoManual = false; return; }
        if (vigilandoManual && sentidoManual != banda.EnRetroceso)
        {
            banda.Apagar();
            vigilandoManual = false;
            return;
        }
        if (!vigilandoManual)
        {
            inicioManual = Time.fixedTime;
            vioHazManual = false;
            sentidoManual = banda.EnRetroceso;
            vigilandoManual = true;
        }
        bool ocupado = sensorEntrada.HazInterrumpido;
        if (ocupado && sentidoManual) vioHazManual = true;
        if (!LectorModbusM100.Disponible || (!sentidoManual && BandejaDetectada()) ||
            (sentidoManual && vioHazManual && !ocupado) ||
            Time.fixedTime - inicioManual >= segundosMaximosTrasladoPortapiezas)
        {
            banda.Apagar();
            vigilandoManual = false;
        }
    }

    private void VigilarRetorno()
    {
        if (!banda.encendido || !banda.EnRetroceso)
        {
            ReiniciarLecturaSalida();
            return;
        }

        if (inicioRetorno < 0f)
            inicioRetorno = Time.fixedTime;

        if (!sensorEntrada.isActiveAndEnabled ||
            Time.fixedTime - inicioRetorno >= segundosMaximosTrasladoPortapiezas)
        {
            Fallar("Retorno sin confirmar. Revisá el haz de entrada y el recorrido del portapiezas.");
            return;
        }

        VigilarHazRetorno(sensorEntrada.HazInterrumpido);
    }

    private void VigilarHazRetorno(bool hazInterrumpido)
    {
        if (hazInterrumpido)
        {
            hazOcupadoEnRetorno = true;
            inicioHazLibre = -1f;
            return;
        }

        if (!hazOcupadoEnRetorno)
            return;

        if (inicioHazLibre < 0f)
            inicioHazLibre = Time.fixedTime;

        if (Time.fixedTime - inicioHazLibre < segundosHazLibre)
            return;

        banda.Apagar();
        portapiezasDevuelto = true;
        ReiniciarLecturaSalida();
        Debug.Log("Portapiezas devuelto. Banda apagada.", this);
    }

    private bool ValidarRecarga()
    {
        if (grua == null || grua.Inspeccion != inspeccion || portapiezas == null ||
            !portapiezas.gameObject.activeInHierarchy || portapiezas.isKinematic ||
            posicionCargaPortapiezas == null || posicionCargaPieza == null ||
            posicionCargaPortapiezas.IsChildOf(portapiezas.transform) ||
            posicionCargaPieza.IsChildOf(portapiezas.transform) ||
            prefabsPiezas == null || prefabsPiezas.Length == 0)
            return false;

        foreach (Rigidbody prefab in prefabsPiezas)
            if (prefab == null || prefab.isKinematic || !prefab.gameObject.activeSelf ||
                prefab.gameObject.scene.IsValid())
                return false;

        return true;
    }

    private void Recargar()
    {
        if (!ValidarRecarga() || banda.encendido || sensorEntrada.HazInterrumpido ||
            sensorInductivo.DetectandoMetal || !inspeccion.PuedeRearmar || !grua.PuedeRearmar)
        {
            Fallar("Recarga detenida. Revisá las marcas, los prefabs, los sensores libres y las posiciones de reposo.");
            return;
        }

        AntesDeRecargar?.Invoke();
        if (pausaSolicitada) return;
        mesa.Apagar();
        inspeccion.RearmarTrasDeposito();
        grua.RearmarTrasDeposito();

        portapiezas.velocity = Vector3.zero;
        portapiezas.angularVelocity = Vector3.zero;
        portapiezas.transform.SetPositionAndRotation(
            posicionCargaPortapiezas.position, posicionCargaPortapiezas.rotation);

        indicePieza %= prefabsPiezas.Length;
        Rigidbody prefab = prefabsPiezas[indicePieza];
        Rigidbody nueva = Instantiate(prefab, posicionCargaPieza.position, posicionCargaPieza.rotation);
        indicePieza++;
        PiezaRecargada?.Invoke(prefab, nueva);
        Physics.SyncTransforms();
        IniciarEntrada();
    }

    private void Fallar(string motivo)
    {
        recibiendo = false;
        Alerta = motivo;
        if (enlaceDelCiclo != null && conPlc) enlaceDelCiclo.Bloquear(motivo);
        if (banda != null) banda.Apagar();
        if (inspeccion != null && string.IsNullOrEmpty(inspeccion.Alerta)) inspeccion.NotificarFalloGrua(motivo);
        Debug.LogError(motivo, this);
    }

    private void ReiniciarLecturaSalida()
    {
        hazOcupadoEnRetorno = false;
        inicioHazLibre = -1f;
    }

}
