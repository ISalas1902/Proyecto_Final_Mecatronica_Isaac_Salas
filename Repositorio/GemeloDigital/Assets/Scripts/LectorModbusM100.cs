using UnityEngine;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-300)]
public sealed class LectorModbusM100 : MonoBehaviour
{
    // Se conserva el nombre del componente para mantener el vínculo de la escena.
    [SerializeField] private bool usarPlc;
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
    [SerializeField] private OrdenBrazo retenedorM201, ventosaCintaM202, ventosaMesaM203, cilindroM204;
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

    public bool UsarPlc => usarPlc;
    public bool Lista => !usarPlc || (sincronizado && sesion != null && sesion.EnLinea);
    public string Estado => usarPlc ? (sesion == null ? (errorMapa ?? "Desconectado") : sesion.Estado) : "Solo gemelo";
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
    }

    private void OnEnable()
    {
        if (!propietario || !usarPlc) return;
        errorMapa = null;
        try
        {
            var mapa = new[] { marcasMesa, marcasCinta, marcasPorticoH, marcasPorticoV };
            sesion = new SesionEstacion(ip, puerto, unitId, Mathf.Clamp(intervaloMs, 20, 200), mapa);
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

    private void LateUpdate()
    {
        if (sesion == null || !configurada) return;
        int mascara = 0;
        if (Activa(retenedorM201)) mascara |= 1;
        if (Activa(ventosaCintaM202)) mascara |= 2;
        if (Activa(ventosaMesaM203)) mascara |= 4;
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
        sesion.ActualizarSalidas(mascara & ~inhibidasAlConectar);
    }

    public bool IntentarLeerBit(int bit, out bool valor)
    {
        valor = false;
        return sesion != null && sesion.LeerBit(bit, out valor);
    }

    public bool IntentarLeer(out bool activo) => IntentarLeerBit(100, out activo);
    public static bool Detecta(int bit, bool activoEnCero = false)
    {
        return Actual != null && Actual.IntentarLeerBit(bit, out bool valor) && valor != activoEnCero;
    }

    internal bool Mover(EjeEstacion eje, int pulsos) => !usarPlc ||
        (sesion != null && sesion.Pedir(eje, pulsos, ControlSecuencia.EnAutomatico));
    internal RespuestaMarcha Respuesta(EjeEstacion eje) => !usarPlc ? RespuestaMarcha.Confirmada :
        (sesion == null ? RespuestaMarcha.Rechazada : sesion.Respuesta(eje));
    internal bool Ocupado(EjeEstacion eje) => sesion != null && sesion.Ocupado(eje);
    internal void Cancelar(EjeEstacion eje) => sesion?.Cancelar(eje);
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

