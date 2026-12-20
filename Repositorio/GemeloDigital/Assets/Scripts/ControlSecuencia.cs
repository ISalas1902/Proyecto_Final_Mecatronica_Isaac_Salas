using UnityEngine;

/// <summary>
/// Coordina la llegada del portapiezas, el permiso de recogida, el retorno y la recarga entre
/// ciclos.
/// </summary>
/// <remarks>
/// Vincular la banda del portapiezas, el pistón, la mesa, el fotoeléctrico y el inductivo del tope.
/// En ciclo continuo, asignar además las dos marcas fijas de carga y los prefabs. Seguir Etapa,
/// AvisoInicio y Alerta. La recepción conectada conserva el paso por el haz y exige presencia
/// simultánea en el tope. El bloqueo queda guardado entre sesiones.
/// </remarks>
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
    /// <summary>
    /// Limita la siguiente ejecución de prueba a una pieza.
    /// </summary>
    internal void DesactivarRecargaParaPrueba() => cicloContinuo = false;
    internal event System.Action AntesDeRecargar;
    internal event System.Action<Rigidbody, Rigidbody> PiezaRecargada;

    /// <summary>
    /// Comprueba la identidad del portapiezas y que las marcas de recarga queden fuera de su
    /// jerarquía.
    /// </summary>
    internal bool MontajeDeLoteValido(Rigidbody bandeja)
    {
        return portapiezas == bandeja && posicionCargaPortapiezas != null && posicionCargaPieza != null &&
            !posicionCargaPortapiezas.IsChildOf(bandeja.transform) && !posicionCargaPieza.IsChildOf(bandeja.transform);
    }

    /// <summary>
    /// Programa las piezas posteriores a la primera y activa la recarga del lote.
    /// </summary>
    internal void PrepararLoteDePrueba(Rigidbody[] siguientes)
    {
        cicloContinuo = true;
        indicePieza = 0;
        prefabsPiezas = siguientes;
    }

    // El ejecutor llama a este método después de registrar el resultado, antes de descargar la escena.
    /// <summary>
    /// Cierra la ejecución autónoma al terminar la corrida y antes de recargar la escena.
    /// </summary>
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

    /// <summary>
    /// En modo continuo difiere la pausa hasta el final del ciclo en curso.
    /// </summary>
    public void SolicitarPausa(bool pausar)
    {
        if (sistemaIniciado && recargaHabilitada)
            pausaSolicitada = pausar;
    }

    public bool PuedeVolverAManual => sistemaIniciado && finRegistrado && (!recargaHabilitada || EnPausa) &&
        string.IsNullOrEmpty(Alerta) && inspeccion != null && inspeccion.PuedeRearmar &&
        grua != null && grua.PuedeRearmar && (!conPlc || (enlaceDelCiclo != null &&
        enlaceDelCiclo.Lista && !enlaceDelCiclo.MovimientosPendientes));

    /// <summary>
    /// Devuelve los controladores al reposo solo cuando PuedeVolverAManual lo permite.
    /// </summary>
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
            if (conPlc && !string.IsNullOrEmpty(Alerta)) return "Bloqueado";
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

    // Una instancia por controlador. Sin tareas, temporizadores o lecturas de red adicionales.
    /// <summary>
    /// Evalúa en memoria la secuencia haz y tope. Conserva los eventos de paso aunque el haz quede
    /// libre. Una vez decidido el resultado, solo Iniciar abre un intento nuevo.
    /// </summary>
    public sealed class Recepcion
    {
        public bool hazF, hazV, topeF, topeV, retener, permiso;
        public float primerHaz, primerTope;
        public string fallo;
        private float margen, total, anterior;

        /// <summary>
        /// Vacía las confirmaciones y fija los tiempos en segundos. La ventana entre fuentes debe
        /// caber dentro del plazo total.
        /// </summary>
        public void Iniciar(float ventana, float limite)
        {
            hazF = hazV = topeF = topeV = retener = permiso = false;
            primerHaz = primerTope = -1f;
            anterior = 0f;
            margen = ventana;
            total = limite;
            fallo = null;
            if (!(ventana > 0f && ventana <= limite && limite < float.PositiveInfinity))
                fallo = "Revisar margen y límite total.";
        }

        // Las cuatro entradas parten de cero verificado. El haz es de paso.
        // El inductivo, además de registrar la llegada, debe conservar la presencia.
        /// <summary>
        /// Acumula las detecciones del haz y controla la presencia mantenida en el tope. t es el
        /// tiempo transcurrido en segundos. hf y hv son el paso físico y virtual, tf y tv son las
        /// dos presencias.
        /// </summary>
        public void Evaluar(float t, bool valida, bool hf, bool hv, bool tf, bool tv)
        {
            if (fallo != null || permiso) return;
            if (!valida) { fallo = "Lectura inválida de la entrada."; return; }
            if (!(t >= anterior && t < float.PositiveInfinity))
            { fallo = "Tiempo de observación inválido."; return; }
            anterior = t;
            if (t > total || (!retener && primerHaz >= 0f && t > primerHaz + margen) ||
                (primerTope >= 0f && t > primerTope + margen))
            { Vencer(); return; }

            if (primerHaz < 0f && (hf || hv)) primerHaz = t;
            if (primerTope < 0f && (tf || tv)) primerTope = t;
            hazF |= hf; hazV |= hv;
            topeF |= tf; topeV |= tv;
            if (!retener && (tf || tv))
            {
                fallo = "EV-01 antes de completar la retención de EV-15. Revisar orden y muestreo.";
                return;
            }
            if (hazF && hazV) retener = true;
            if ((topeF && !tf) || (topeV && !tv))
            { fallo = "EV-01 perdió presencia antes de confirmar la posición."; return; }
            if (retener && tf && tv) { permiso = true; return; }
            if (t >= total || (!retener && primerHaz >= 0f && t >= primerHaz + margen) ||
                (primerTope >= 0f && t >= primerTope + margen)) Vencer();
        }

        /// <summary>
        /// Determina qué confirmación faltó al vencer el plazo de paso o de llegada.
        /// </summary>
        private void Vencer()
        {
            if (!retener)
                fallo = hazF ? "EV-15 sin paso virtual." : hazV ? "EV-15 sin paso físico." :
                    "EV-15 sin paso en ambas fuentes.";
            else
                fallo = topeF ? "EV-01 sin presencia virtual." : topeV ? "EV-01 sin presencia física." :
                    "EV-01 sin llegada en ambas fuentes.";
        }
    }

    private readonly Recepcion entrada = new Recepcion();
    private const string ClaveBloqueo = "TFG.Recepcion.Pendiente.1";
    public static bool RevisionPendiente => PlayerPrefs.HasKey(ClaveBloqueo);
    public static string MotivoPendiente => PlayerPrefs.GetString(ClaveBloqueo, "");
    public bool RevisionRegistrada { get; private set; }
    private float inicioReal;
    private int intento;
    private bool esperaRecogida;
    public string DiagnosticoEntrada => entrada.fallo ?? (entrada.permiso ? "EV-01 confirmado" :
        entrada.retener ? "Esperando EV-01" : "Esperando EV-15");
    public string EventosEntrada => "EV-15 F/V " + Bit(entrada.hazF) + "/" + Bit(entrada.hazV) +
        "   EV-01 F/V " + Bit(entrada.topeF) + "/" + Bit(entrada.topeV);
    private static string Bit(bool x) => x ? "1" : "0";
    private float TiempoReal => Time.realtimeSinceStartup - inicioReal;

    // El historial se crea solo en conectado. La exportación corre por cuenta del Editor.
    private readonly System.Collections.Generic.List<string[]> historial =
        new System.Collections.Generic.List<string[]>();
    /// <summary>
    /// Entrega una copia del arreglo exterior de filas de recepción para que el editor las exporte.
    /// </summary>
    public string[][] CopiarHistorial() => historial.ToArray();
    public int RegistrosEntrada => historial.Count;
    /// <summary>
    /// Añade una fila con hora UTC, señales instantáneas y eventos retenidos. Al alcanzar 1000
    /// filas descarta las 100 más antiguas.
    /// </summary>
    private void Anotar(string hecho, string nota, bool valida = false,
        bool hf = false, bool hv = false, bool tf = false, bool tv = false)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var plc = LectorModbusM100.Actual;
        bool ciclo = intento > 0;
        if (historial.Count >= 1000) historial.RemoveRange(0, 100);
        historial.Add(new string[] {
            System.DateTime.UtcNow.ToString("o"), gameObject.scene.name, intento.ToString(),
            ciclo ? TiempoReal.ToString("F3", inv) : "", hecho, nota,
            plc != null ? plc.MargenSegundos.ToString("R",inv) : "",
            segundosMaximosTrasladoPortapiezas.ToString("R",inv),
            plc != null && plc.HazVerificado ? Bit(plc.HazActivoEnCero) : "",
            valida ? Bit(hf) : "", valida ? Bit(hv) : "", valida ? Bit(tf) : "", valida ? Bit(tv) : "",
            ciclo ? Bit(entrada.hazF) : "", ciclo ? Bit(entrada.hazV) : "",
            ciclo ? Bit(entrada.topeF) : "", ciclo ? Bit(entrada.topeV) : ""
        });
    }

    private bool SensoresDisponibles()
    {
        return sensorEntrada != null && sensorEntrada.MuestraLocalValida &&
            sensorInductivo != null && sensorInductivo.isActiveAndEnabled;
    }

    private bool Libres(LectorModbusM100 plc)
    {
        return plc != null && plc.LeerRecepcion(out bool h, out bool t) && !h && !t &&
            SensoresDisponibles() && !sensorEntrada.HazLocal && !sensorInductivo.MetalLocal;
    }

    /// <summary>
    /// Devuelve el impedimento para iniciar en conectado o null si se admite la recepción.
    /// </summary>
    private string ValidarEntrada()
    {
        if (RevisionPendiente) return "Recepción bloqueada. Revisá y rearmá en Prueba.";
        if (enlaceDelCiclo == null || enlaceDelCiclo.SoloLectura) return "Sin conexión funcional.";
        if (!(enlaceDelCiclo.MargenSegundos <= segundosMaximosTrasladoPortapiezas &&
            segundosMaximosTrasladoPortapiezas < float.PositiveInfinity))
            return "El margen debe caber en el plazo total de traslado.";
        if (!Libres(enlaceDelCiclo)) return "Verificá lectura, polaridad y reposo libre de EV-15 y EV-01.";
        if (mesa.encendido || piston.subir || banda.encendido ||
            !inspeccion.CoincideEntrada(sensorInductivo, banda))
            return "Revisá el reposo y las referencias comunes de recepción e inspección.";
        return null;
    }

    /// <summary>
    /// Propaga el primer fallo, registra el intento y guarda la causa en PlayerPrefs para revisarla
    /// en otra sesión.
    /// </summary>
    private void BloquearEntrada(string causa)
    {
        if (!string.IsNullOrEmpty(Alerta)) return;
        esperaRecogida = false;
        entrada.fallo = causa;
        entrada.permiso = false;
        RevisionRegistrada = false;
        // La ruta original de fallo cierra la sesión. No intenta reanudarla.
        Fallar("Recepción bloqueada. " + causa);
        Anotar("bloqueo", causa);
        PlayerPrefs.SetString(ClaveBloqueo, causa);
        PlayerPrefs.Save();
    }

    /// <summary>
    /// Registra una nota en una sesión de solo lectura y deja pendiente el rearme explícito.
    /// </summary>
    public bool RegistrarRevision(string nota)
    {
        var plc = LectorModbusM100.Actual;
        if (!Application.isPlaying || sistemaIniciado || !RevisionPendiente || plc == null ||
            !plc.SoloLectura || !plc.Lista || string.IsNullOrWhiteSpace(nota)) return false;
        Anotar("revision", MotivoPendiente + " | " + nota.Trim());
        RevisionRegistrada = true;
        return true;
    }

    /// <summary>
    /// Comprueba la revisión, el reposo y los sensores libres. Al borrar el bloqueo mantiene la
    /// sesión en solo lectura.
    /// </summary>
    public bool RearmarEntrada()
    {
        var plc = LectorModbusM100.Actual;
        if (!Application.isPlaying || sistemaIniciado || !RevisionPendiente || !RevisionRegistrada ||
            plc == null || !plc.SoloLectura || plc.MovimientosPendientes || !Libres(plc) ||
            banda == null || banda.encendido || piston == null || piston.subir ||
            mesa == null || mesa.encendido) return false;
        Anotar("rearme", MotivoPendiente, true);
        PlayerPrefs.DeleteKey(ClaveBloqueo);
        PlayerPrefs.Save();
        RevisionRegistrada = false;
        return true; // La sesión actual permanece en solo lectura.
    }

    /// <summary>
    /// Lee por separado las fuentes física y virtual. La primera detección del tope detiene la
    /// banda mientras se decide el permiso.
    /// </summary>
    private void VigilarEntrada()
    {
        if (enlaceDelCiclo == null || enlaceDelCiclo.SoloLectura || !enlaceDelCiclo.LeerRecepcion(out bool hf, out bool tf))
        { BloquearEntrada("Se perdió la lectura vigente del PLC."); return; }
        if (!SensoresDisponibles() || banda == null || !banda.isActiveAndEnabled ||
            banda.EnRetroceso || piston == null || !piston.isActiveAndEnabled ||
            mesa == null || !mesa.isActiveAndEnabled || mesa.encendido)
        { BloquearEntrada("Configuración local o estado de entrada inválido."); return; }
        bool hv = sensorEntrada.HazLocal, tv = sensorInductivo.MetalLocal;
        if ((tf || tv) && banda.encendido) banda.Apagar(); // Ninguna segunda confirmación retrasa la orden de parada.
        bool cambio = (hf && !entrada.hazF) || (hv && !entrada.hazV) ||
            (tf && !entrada.topeF) || (tv && !entrada.topeV);
        bool retenido = entrada.retener;
        entrada.Evaluar(TiempoReal, true, hf, hv, tf, tv);
        if (cambio || entrada.fallo != null)
            Anotar("muestra", DiagnosticoEntrada, true, hf, hv, tf, tv);
        if (entrada.fallo != null) { BloquearEntrada(entrada.fallo); return; }
        if (entrada.permiso)
        {
            esperaRecogida = true;
            ConfirmarLlegada();
            Anotar("habilitar_mesa", "Se ordenó habilitar la mesa.", true, hf, hv, tf, tv);
            return;
        }
        if (entrada.retener && !retenido) piston.Subir();
    }

    // El brazo tiene su propio Update. Cerrar también esa ruta de avance.
    /// <summary>
    /// Justo antes de mover el brazo vuelve a comprobar las dos presencias en conectado. Una
    /// pérdida de confirmación bloquea el intento.
    /// </summary>
    internal bool PermitirRecogida()
    {
        if (!conPlc) return true;
        if (!sistemaIniciado || recibiendo || !esperaRecogida || !entrada.permiso ||
            !string.IsNullOrEmpty(Alerta)) return false;
        if (enlaceDelCiclo == null || !enlaceDelCiclo.LeerRecepcion(out bool hf, out bool tf) ||
            !tf || !SensoresDisponibles() || !sensorInductivo.MetalLocal)
        {
            BloquearEntrada("EV-01 sin confirmación vigente al iniciar la recogida.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Registra el inicio de la orden de recogida una vez concedido el permiso.
    /// </summary>
    internal void ComenzarRecogida()
    {
        if (!conPlc) return;
        esperaRecogida = false;
        Anotar("recogida", "Inicio de la recogida, sin confirmación mecánica.");
    }

    private void Awake()
    {
        Actual = this;
        if (banda != null) banda.ConfigurarCinta(false);
        if (sensorInductivo != null) sensorInductivo.ConfigurarEntrada(100);
    }

    private void OnDestroy() { if (Actual == this) Actual = null; }

    /// <summary>
    /// Valida referencias, reposo y disponibilidad del enlace antes de solicitar la entrada. Si se
    /// rechaza el inicio, consultar AvisoInicio.
    /// </summary>
    public void IniciarSistema()
    {
        if (!Application.isPlaying || sistemaIniciado)
            return;

        AvisoInicio = null;
        if (banda != null && banda.encendido)
        {
            AvisoInicio = "Apaga la banda antes de iniciar el ciclo.";
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }

        if (banda == null || piston == null || mesa == null ||
            sensorEntrada == null || sensorInductivo == null)
        {
            AvisoInicio = "Faltan referencias en ControlSecuencia.";
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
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
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }

        if (!inspeccion.EsperandoPortapiezas ||
            (mesa.EtapaActual != ControlPlataforma.Etapa.Reposo &&
             mesa.EtapaActual != ControlPlataforma.Etapa.EnReferencia))
        {
            AvisoInicio = "La secuencia ya avanzó. Iniciá esta prueba desde una nueva ejecución de Play.";
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }

        if (cicloContinuo && !ValidarRecarga())
        {
            AvisoInicio = "Para el ciclo continuo, asigná la grúa, el Rigidbody dinámico del portapiezas, las dos marcas de carga fijas y los prefabs con Rigidbody.";
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }

        enlaceDelCiclo = LectorModbusM100.Actual;
        conPlc = enlaceDelCiclo != null && enlaceDelCiclo.UsarPlc;
        if (conPlc && enlaceDelCiclo.SoloLectura)
        {
            AvisoInicio = "Solo lectura. " + enlaceDelCiclo.MotivoLectura;
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }
        if (conPlc && (!enlaceDelCiclo.Lista || enlaceDelCiclo.MovimientosPendientes))
        {
            AvisoInicio = "Espera la conexión y el fin de las pruebas manuales.";
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }
        if (piston.subir || !mesa.SensoresConfigurados || mesa.PruebaActiva || !mesa.Motor.ConsignaValida ||
            !inspeccion.ListaParaAuto() || grua == null || !grua.ListaParaAuto())
        {
            AvisoInicio = "Revisa el montaje, las consignas y las órdenes manuales. La grúa debe estar vacía y en reposo.";
            Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this);
            return;
        }
        if (conPlc)
        {
            AvisoInicio = ValidarEntrada();
            if (AvisoInicio != null) { Debug.LogWarning(EtiquetasEstacion.Mostrar(AvisoInicio), this); return; }
        }
        inspeccion.ActivarAutomatico();
        recargaHabilitada = cicloContinuo;
        sistemaIniciado = true;
        mediciones.ActivarAvanceAutomatico();
        IniciarEntrada();
        if (string.IsNullOrEmpty(Alerta)) Debug.Log("Secuencia iniciada desde ControlSecuencia.", this);
    }

    /// <summary>
    /// Reinicia la vigilancia del transporte para esta pieza. En conectado inicia también la
    /// ventana de recepción.
    /// </summary>
    private void IniciarEntrada()
    {
        inicioCiclo = Time.time;
        inicioRetorno = -1f;
        recibiendo = true;
        portapiezasDevuelto = false;
        finRegistrado = false;
        if (conPlc)
        {
            intento++;
            inicioReal = Time.realtimeSinceStartup;
            esperaRecogida = false;
            entrada.Iniciar(enlaceDelCiclo.MargenSegundos, segundosMaximosTrasladoPortapiezas);
            string motivo = ValidarEntrada();
            if (motivo != null) { BloquearEntrada(motivo); return; }
            Anotar("inicio", "Sensores libres", true);
            banda.Avanzar();
            return;
        }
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
        if (!cerrando && sistemaIniciado && string.IsNullOrEmpty(Alerta))
        {
            if (conPlc && (recibiendo || esperaRecogida)) BloquearEntrada("Se deshabilitó el control durante la recepción.");
            else Fallar("Control Sistema desactivado durante el ciclo.");
        }
        ReiniciarLecturaSalida();
    }

    private void ProcesarHazEntrada(bool hazInterrumpido)
    {

        if (!sistemaIniciado || !recibiendo)
            return;

        if (conPlc) return; // La entrada conectada se evalúa con las dos fuentes separadas.
        if (!hazInterrumpido || banda.EnRetroceso || BandejaDetectada())
            return;

        piston.Subir();
        Debug.Log(EtiquetasEstacion.Entrada + " | Paso detectado. Orden de subir el pistón.", this);
    }

    private bool BandejaDetectada() => sensorInductivo != null && sensorInductivo.DetectandoMetal;

    private void ProcesarDeteccionMetal(bool hayMetal)
    {

        if (!sistemaIniciado || !recibiendo)
            return;

        if (!hayMetal || banda.EnRetroceso)
            return;
        if (conPlc)
        {
            if (banda != null) banda.Apagar(); // El contacto local puede llegar entre dos FixedUpdate.
            VigilarEntrada();
            return;
        }

        ConfirmarLlegada();
    }

    private void ConfirmarLlegada()
    {
        if (conPlc && (!recibiendo || !entrada.permiso || !esperaRecogida ||
            !string.IsNullOrEmpty(Alerta))) return;
        recibiendo = false;
        banda.Apagar();
        piston.Bajar();
        mesa.Encender();

        Debug.Log(
            EtiquetasEstacion.Tope + " | Portapiezas en posición. Banda apagada, pistón bajando y mesa habilitada.",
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
        if (conPlc && (enlaceDelCiclo == null || enlaceDelCiclo.SoloLectura || !enlaceDelCiclo.Lista))
        {
            string motivo = enlaceDelCiclo != null ? enlaceDelCiclo.Estado : "Se perdió la conexión configurada para este ciclo.";
            if (recibiendo || esperaRecogida) BloquearEntrada(motivo);
            else Fallar(motivo);
            return;
        }
        if (!string.IsNullOrEmpty(inspeccion.Alerta))
        {
            Fallar(inspeccion.Alerta);
            return;
        }
        if (recibiendo)
        {
            if (conPlc) { VigilarEntrada(); return; }
            if (BandejaDetectada()) ConfirmarLlegada();
            else if (Time.fixedTime - inicioCiclo >= segundosMaximosTrasladoPortapiezas)
                Fallar(EtiquetasEstacion.Tope + " | El portapiezas no llegó al tope.");
        }
        if (conPlc && esperaRecogida && !PermitirRecogida()) return;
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
            Fallar(EtiquetasEstacion.Entrada + " | Retorno sin confirmar. Revisá el haz de entrada y el recorrido del portapiezas.");
            return;
        }

        VigilarHazRetorno(sensorEntrada.HazInterrumpido);
    }

    /// <summary>
    /// Exige que el portapiezas atraviese el haz y lo deje libre el tiempo configurado antes de
    /// confirmar el retorno.
    /// </summary>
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

    /// <summary>
    /// Prepara la siguiente pieza mientras el sistema está en reposo y comunica el cambio al
    /// ejecutor de lotes.
    /// </summary>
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

    /// <summary>
    /// Guarda la causa, detiene la banda y comunica la incidencia al enlace y al brazo.
    /// </summary>
    private void Fallar(string motivo)
    {
        recibiendo = false;
        Alerta = motivo;
        if (enlaceDelCiclo != null && conPlc) enlaceDelCiclo.Bloquear(motivo);
        if (banda != null) banda.Apagar();
        if (inspeccion != null && string.IsNullOrEmpty(inspeccion.Alerta))
        {
            if (conPlc && entrada.fallo != null) inspeccion.NotificarFalloEntrada(motivo);
            else inspeccion.NotificarFalloGrua(motivo);
        }
        Debug.LogError(EtiquetasEstacion.Mostrar(motivo), this);
    }

    private void ReiniciarLecturaSalida()
    {
        hazOcupadoEnRetorno = false;
        inicioHazLibre = -1f;
    }

}
