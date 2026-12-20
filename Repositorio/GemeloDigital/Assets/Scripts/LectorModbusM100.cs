using UnityEngine;

/// <summary>
/// Enlaza los componentes de la escena con una sesión Modbus TCP y publica la última lectura
/// disponible.
/// </summary>
/// <remarks>
/// Usar una única instancia. Configurar modalidad, polaridad de entrada, margen, red y pares de
/// marcha y fin antes de entrar en Play. Comprobar UsarPlc, SoloLectura, Estado y Lista. La
/// modalidad funcional puede enviar órdenes desde la conexión. Un valor falso sin lectura válida no
/// acredita un sensor libre.
/// </remarks>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-300)]
public sealed class LectorModbusM100 : MonoBehaviour
{
    // Se conserva el nombre del componente para mantener el vínculo de la escena.
    [SerializeField] private bool usarPlc;
    /// <summary>
    /// En PruebaSoloLectura se inhiben las escrituras. Funcional las permite desde el inicio de la
    /// sesión si se cumplen las condiciones de configuración.
    /// </summary>
    public enum Modalidad { PruebaSoloLectura, Funcional }
    /// <summary>
    /// Indica qué nivel eléctrico representa un haz interrumpido en la entrada del portapiezas.
    /// </summary>
    public enum PolaridadHaz { SinVerificar, ActivaEnCero, ActivaEnUno }
    [SerializeField] private Modalidad modalidad;
    [SerializeField] private PolaridadHaz polaridadEntrada;
    [SerializeField, Min(0f)] private float margenConfirmacion;
    private bool conConexion, lecturaPasiva;
    private PolaridadHaz polaridadFija;
    public bool SoloLectura => UsarPlc && lecturaPasiva;
    public bool HazVerificado => polaridadFija == PolaridadHaz.ActivaEnCero ||
        polaridadFija == PolaridadHaz.ActivaEnUno;
    public bool HazActivoEnCero => polaridadFija != PolaridadHaz.ActivaEnUno;
    public float MargenSegundos { get; private set; }
    public string MotivoLectura { get; private set; }
    [SerializeField] private string ip = "192.168.0.12";
    [SerializeField] private int puerto = 502;
    [SerializeField] private byte unitId = 255;
    [SerializeField, Range(20, 200)] private int intervaloMs = 50;

    [SerializeField] private MarcasMotorPlc marcasPorticoV = new MarcasMotorPlc(250, 251);
    [SerializeField] private MarcasMotorPlc marcasPorticoH = new MarcasMotorPlc(240, 241);
    [SerializeField] private MarcasMotorPlc marcasCinta = new MarcasMotorPlc(230, 231);
    [SerializeField] private MarcasMotorPlc marcasMesa = new MarcasMotorPlc(220, 11);

    private enum OrdenBrazo { SinAsignar, SubirPiston, BaseEnPosicion2, BrazoEnPosicion2, ExtenderBoquilla }
    [Tooltip("Selecciona una acción únicamente después de verificar su válvula en la planta.")]
    [SerializeField] private OrdenBrazo cilindroM204;
    public static LectorModbusM100 Actual { get; private set; }
    private SesionEstacion sesion;
    private string errorMapa;
    private ControlBandas banda;
    private ControlPiston piston;
    private ControlSuccion ventosa;
    private ControlCierreGarra pinza;
    private ElevacionGarra portico;
    private MovimientoDesplazador desplazador;
    private ControlBaseSuccion baseBrazo;
    private ControlPosturasBrazo brazo;
    private bool configurada, propietario, sincronizado;
    private int inhibidasAlConectar;

    public bool UsarPlc => propietario ? conConexion : usarPlc;
    public bool Lista => !UsarPlc || (sincronizado && sesion != null && sesion.EnLinea);
    public string Estado => UsarPlc ? (sesion == null ? (errorMapa ?? "Desconectado") : sesion.Estado) : "Solo gemelo";
    public string UltimaOrden => sesion?.UltimaOrden;
    public static bool Disponible => Actual == null || Actual.Lista;
    public bool MovimientosPendientes
    {
        get
        {
            for (int i = 0; i < 4; i++) if (Ocupado((EjeEstacion)i)) return true;
            return false;
        }
    }

    /// <summary>
    /// Fija la modalidad y la polaridad para toda la sesión. La revisión pendiente o una
    /// configuración incompleta inhiben los mandos conectados.
    /// </summary>
    private void Awake()
    {
        if (Actual != null && Actual != this)
        {
            Debug.LogError("Hay dos conexiones. Conserva una sola en Conexion.", this);
            enabled = false;
            return;
        }
        Actual = this;
        propietario = true;
        // Congelar la modalidad durante toda la sesión, incluidos OnDisable/OnEnable.
        conConexion = usarPlc;
        polaridadFija = polaridadEntrada;
        MargenSegundos = margenConfirmacion;
        if (modalidad != Modalidad.Funcional) MotivoLectura = "Prueba de entradas";
        else if (ControlSecuencia.RevisionPendiente) MotivoLectura = "Rearme pendiente";
        else if (!HazVerificado) MotivoLectura = "Falta verificar la polaridad de EV-15";
        else if (!(MargenSegundos > 0f) || float.IsInfinity(MargenSegundos))
            MotivoLectura = "Falta un margen de confirmación válido";
        lecturaPasiva = MotivoLectura != null;
    }

    private void OnEnable()
    {
        if (!propietario || !UsarPlc) return;
        if (ControlSecuencia.RevisionPendiente)
        {
            lecturaPasiva = true;
            MotivoLectura = "Rearme pendiente al abrir el enlace";
        }
        errorMapa = null;
        try
        {
            var mapa = new[] { marcasMesa, marcasCinta, marcasPorticoH, marcasPorticoV };
            sesion = new SesionEstacion(ip, puerto, unitId, Mathf.Clamp(intervaloMs, 20, 200), mapa, lecturaPasiva);
        }
        catch (System.ArgumentException ex)
        {
            errorMapa = ex.Message;
            Debug.LogError(errorMapa, this);
        }
    }

    private void Start()
    {
        var control = ControlSecuencia.Actual;
        var inspeccion = control != null && control.Mesa != null ? control.Mesa.GetComponent<SecuenciaInspeccion>() : null;
        var grua = control != null ? control.GetComponent<SecuenciaGrua>() : null;
        banda = control != null ? control.Banda : null;
        if (banda == null)
            foreach (var candidata in FindObjectsOfType<ControlBandas>())
                if (!candidata.EsCintaPiezas) { banda = candidata; break; }
        piston = control != null && control.Piston != null ? control.Piston : FindObjectOfType<ControlPiston>();
        portico = grua != null && grua.Elevacion != null ? grua.Elevacion : FindObjectOfType<ElevacionGarra>();
        pinza = portico != null && portico.controlCierre != null ? portico.controlCierre : FindObjectOfType<ControlCierreGarra>();
        ventosa = inspeccion != null && inspeccion.Boquilla != null ? inspeccion.Boquilla : FindObjectOfType<ControlSuccion>();
        desplazador = inspeccion != null && inspeccion.Desplazador != null ? inspeccion.Desplazador : FindObjectOfType<MovimientoDesplazador>();
        baseBrazo = inspeccion != null && inspeccion.BaseBrazo != null ? inspeccion.BaseBrazo : FindObjectOfType<ControlBaseSuccion>();
        brazo = inspeccion != null && inspeccion.Posturas != null ? inspeccion.Posturas : FindObjectOfType<ControlPosturasBrazo>();
        configurada = true;
    }

    private bool Activa(OrdenBrazo orden)
    {
        switch (orden)
        {
            case OrdenBrazo.SubirPiston: return piston != null && piston.isActiveAndEnabled && piston.subir;
            case OrdenBrazo.BaseEnPosicion2: return baseBrazo != null && baseBrazo.isActiveAndEnabled && baseBrazo.irAPosicion2;
            case OrdenBrazo.BrazoEnPosicion2: return brazo != null && brazo.isActiveAndEnabled && brazo.irAPosicion2;
            case OrdenBrazo.ExtenderBoquilla: return ventosa != null && ventosa.isActiveAndEnabled && ventosa.extender;
            default: return false;
        }
    }

    /// <summary>
    /// Consolida los mandos locales y envía el estado solicitado a la sesión. En solo lectura se
    /// limita a actualizar la disponibilidad.
    /// </summary>
    private void LateUpdate()
    {
        if (sesion == null || !configurada) return;
        if (lecturaPasiva)
        {
            sincronizado = sesion.EnLinea;
            return;
        }
        int mascara = 0;
        if (Activa(cilindroM204)) mascara |= 8;
        if (ventosa != null && ventosa.isActiveAndEnabled && ventosa.vacioActivo) mascara |= 16;
        // El cierre se deshabilita temporalmente cuando ElevacionGarra conserva la unión.
        if ((pinza != null && pinza.isActiveAndEnabled && pinza.cerrar) ||
            (portico != null && portico.PiezaSujeta)) mascara |= 32;
        if (desplazador != null && desplazador.isActiveAndEnabled && desplazador.extender) mascara |= 64;
        if (banda != null && banda.isActiveAndEnabled && banda.encendido) mascara |= banda.EnRetroceso ? 128 : 256;
        if (!sesion.EnLinea) sincronizado = false;
        else if (!sincronizado)
        {
            // Una casilla guardada en la escena no constituye una orden nueva.
            inhibidasAlConectar = mascara;
            sincronizado = true;
        }
        inhibidasAlConectar &= mascara;
        bool? pistonGuardado = piston != null && piston.isActiveAndEnabled ? (bool?)!piston.subir : null;
        bool? brazoEnPosicion2 = brazo != null && brazo.isActiveAndEnabled ? (bool?)brazo.irAPosicion2 : null;
        sesion.ActualizarSalidas(mascara & ~inhibidasAlConectar, pistonGuardado, brazoEnPosicion2);
    }

    /// <summary>
    /// Devuelve true si las dos marcas proceden de una lectura válida. Normaliza el haz con la
    /// polaridad configurada y devuelve la presencia del tope.
    /// </summary>
    public bool LeerRecepcion(out bool haz, out bool tope)
    {
        haz = tope = false;
        if (!UsarPlc || !Lista || !HazVerificado || sesion == null ||
            !sesion.LeerEntrada(out bool bruto, out tope)) return false;
        haz = bruto != HazActivoEnCero;
        return true;
    }

    /// <summary>
    /// Distingue la disponibilidad de la muestra del valor bruto de la marca solicitada.
    /// </summary>
    public bool IntentarLeerBit(int bit, out bool valor)
    {
        valor = false;
        return sesion != null && sesion.LeerBit(bit, out valor);
    }

    /// <summary>
    /// Consulta la detección del tope en %M100 mediante la misma comprobación de vigencia que el
    /// resto de bits.
    /// </summary>
    public bool IntentarLeer(out bool activo) => IntentarLeerBit(100, out activo);
    /// <summary>
    /// Evalúa una marca con la polaridad indicada. Si se necesita distinguir una lectura inválida
    /// de una entrada libre, usar IntentarLeerBit.
    /// </summary>
    public static bool Detecta(int bit, bool activoEnCero = false)
    {
        if (bit == 114 && Actual != null && !Actual.HazVerificado) return false;
        return Actual != null && Actual.IntentarLeerBit(bit, out bool valor) && valor != activoEnCero;
    }

    /// <summary>
    /// Pide una marcha con pulsos firmados en el eje. En modo autónomo la operación queda en la
    /// simulación.
    /// </summary>
    internal bool Mover(EjeEstacion eje, int pulsos) => !UsarPlc ||
        (!lecturaPasiva && sesion != null && sesion.Pedir(eje, pulsos, ControlSecuencia.EnAutomatico));
    /// <summary>
    /// Consulta el resultado de la petición de marcha, independiente de la posición física del eje.
    /// </summary>
    internal RespuestaMarcha Respuesta(EjeEstacion eje) => !UsarPlc ? RespuestaMarcha.Confirmada :
        (sesion == null ? RespuestaMarcha.Rechazada : sesion.Respuesta(eje));
    /// <summary>
    /// Indica si el eje sigue gestionando una orden de la sesión.
    /// </summary>
    internal bool Ocupado(EjeEstacion eje) => sesion != null && sesion.Ocupado(eje);
    /// <summary>
    /// Solicita la cancelación de la maniobra pendiente de un eje.
    /// </summary>
    internal void Cancelar(EjeEstacion eje) => sesion?.Cancelar(eje);
    /// <summary>
    /// Transmite a la sesión la causa de la inhibición de nuevos mandos.
    /// </summary>
    internal void Bloquear(string motivo) => sesion?.Bloquear(motivo);

    private void OnDisable()
    {
        sincronizado = false;
        sesion?.Cerrar();
        sesion = null;
    }

    private void OnDestroy()
    {
        if (Actual == this) Actual = null;
    }
}

