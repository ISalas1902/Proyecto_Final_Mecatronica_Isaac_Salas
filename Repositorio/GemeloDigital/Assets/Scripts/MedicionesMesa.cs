using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(ControlPlataforma))]
public class MedicionesMesa : MonoBehaviour
{
    public enum MaterialPieza { SinLectura, Metalica, Plastica }

    [Header("Sensores de la mesa")]
    [SerializeField] private SensorAltura altura;
    [SerializeField] private SensorColor color;
    [SerializeField] private SensorClaroOscuro brillo;

    [Header("Avance desde S2 hasta el pin")]
    [SerializeField] private bool avanzarTrasMedir;
    [Min(1f)] [SerializeField] private float segundosMaximosDesplazador = 45f;

    [Header("Lecturas de esta pieza")]
    [SerializeField] private Rigidbody piezaDelCiclo;
    [SerializeField] private MaterialPieza material;
    [SerializeField] private bool alturaLeida;
    [SerializeField] private float alturaUnidadesUnity;
    [SerializeField] private SensorColor.ColorPieza colorLeido;
    [SerializeField] private bool brilloLeido;
    [SerializeField] private float brilloMedido;
    [SerializeField] private bool presenciaFinal;
    [SerializeField] private string alerta;

    private ControlPlataforma mesa;
    private ControlPlataforma.Etapa parada = ControlPlataforma.Etapa.Reposo;
    private bool esperandoRetraer;
    private float segundosEspera;

    public SensorAltura SensorDeAltura => altura;
    public string MedidaVisible
    {
        get
        {
            if (!alturaLeida) return "Sin medida";
            return SensorAltura.Formatear(alturaUnidadesUnity);
        }
    }
    public string Alerta => alerta;
    internal SensorColor.ColorPieza ColorMedido => colorLeido;
    internal bool ColorFueraDeAdmision => colorLeido == SensorColor.ColorPieza.Rojo;
    internal bool BrilloLeido => brilloLeido;
    internal float BrilloMedido => brilloMedido;
    internal bool PresenciaFinal => presenciaFinal;
    internal bool AlturaFueraDeLimites { get; private set; }
    public Rigidbody PiezaDelCiclo => piezaDelCiclo;
    public MaterialPieza MaterialMedido => material;
    public bool AlturaLeida => alturaLeida;
    public float AlturaUnidadesUnity => alturaUnidadesUnity;
    public bool InspeccionCompletada =>
        isActiveAndEnabled && mesa != null &&
        mesa.EtapaActual == ControlPlataforma.Etapa.Finalizado &&
        piezaDelCiclo != null && string.IsNullOrEmpty(alerta) &&
        material != MaterialPieza.SinLectura && alturaLeida &&
        (colorLeido == SensorColor.ColorPieza.Blanco || colorLeido == SensorColor.ColorPieza.Negro) && presenciaFinal;

    public void ActivarAvanceAutomatico()
    {
        avanzarTrasMedir = true;
    }

    public bool RegistrarPieza(Rigidbody pieza)
    {
        if (!isActiveAndEnabled || mesa == null || !mesa.EnReferenciaParaCarga || pieza == null)
            return false;

        if (piezaDelCiclo != null)
            return piezaDelCiclo == pieza;

        LimpiarCiclo();
        piezaDelCiclo = pieza;
        Debug.Log("Mediciones vinculadas a " + pieza.name, this);
        return true;
    }

    private void Awake()
    {
        mesa = GetComponent<ControlPlataforma>();
        piezaDelCiclo = null;
        LimpiarCiclo();
    }

    private void OnEnable()
    {
        mesa.ActivarMediciones();
        mesa.ReferenciaDeCargaAlcanzada += PrepararCiclo;
        if (mesa.EnReferenciaParaCarga && piezaDelCiclo == null)
            LimpiarCiclo();
    }

    private void OnDisable()
    {
        if (mesa != null)
            mesa.ReferenciaDeCargaAlcanzada -= PrepararCiclo;
    }

    internal void PrepararCiclo()
    {
        piezaDelCiclo = null;
        LimpiarCiclo();
    }

    private void LimpiarCiclo()
    {
        material = MaterialPieza.SinLectura;
        alturaLeida = false;
        AlturaFueraDeLimites = false;
        alturaUnidadesUnity = 0f;
        colorLeido = SensorColor.ColorPieza.Desconocido;
        brilloLeido = false;
        brilloMedido = 0f;
        presenciaFinal = false;
        alerta = "";
        parada = ControlPlataforma.Etapa.Reposo;
        esperandoRetraer = false;
        segundosEspera = 0f;
    }

    private void FixedUpdate()
    {
        if (!mesa.isActiveAndEnabled || !mesa.encendido || !mesa.LecturaPendiente ||
            !string.IsNullOrEmpty(alerta))
            return;

        if (parada != mesa.EtapaActual)
        {
            // Dejar pasar un paso de física con la mesa ya detenida.
            parada = mesa.EtapaActual;
            esperandoRetraer = false;
            segundosEspera = 0f;
            return;
        }

        if (piezaDelCiclo == null)
        {
            Fallar("Falta el Rigidbody de la pieza del ciclo.");
            return;
        }

        switch (parada)
        {
            case ControlPlataforma.Etapa.Sensor2:
                LeerMaterial();
                break;
            case ControlPlataforma.Etapa.Sensor3:
                LeerAltura();
                break;
            case ControlPlataforma.Etapa.Sensor4:
                LeerColor();
                break;
            case ControlPlataforma.Etapa.Sensor5:
                LeerBrillo();
                break;
            case ControlPlataforma.Etapa.Sensor6:
                presenciaFinal = mesa.sensor6 != null && mesa.sensor6.ContienePieza(piezaDelCiclo);
                if (presenciaFinal)
                    Completar("S6 | Presencia confirmada");
                else
                    Fallar("S6 no confirma la presencia de la pieza del ciclo.");
                break;
        }
    }

    private void LeerMaterial()
    {
        if (mesa.sensor2 == null ||
            !mesa.sensor2.IntentarLeerMaterial(piezaDelCiclo, out bool esMetal))
        {
            Fallar("S2 sin lectura. Revisá la presencia de la pieza y la señal del inductivo.");
            return;
        }
        material = esMetal ? MaterialPieza.Metalica : MaterialPieza.Plastica;
        Completar("S2 | Material " + (esMetal ? "metálico" : "plástico"));
    }

    private void LeerAltura()
    {
        if (altura == null || !altura.isActiveAndEnabled || altura.desplazador == null ||
            !altura.desplazador.isActiveAndEnabled)
        {
            Fallar("S3 requiere el sensor de altura y su desplazador activos.");
            return;
        }

        MovimientoDesplazador carro = altura.desplazador;
        segundosEspera += Time.fixedDeltaTime;
        if (esperandoRetraer)
        {
            if (carro.EstaRetraido)
                Completar("S3 | Altura " + alturaUnidadesUnity.ToString("F3") +
                          " unidades Unity | Desplazador retraído");
            else if (segundosEspera >= segundosMaximosDesplazador)
                Fallar("S3 agotó la espera de retracción.");
            return;
        }

        if (!carro.EstaExtendido)
        {
            if (segundosEspera >= segundosMaximosDesplazador)
                Fallar("S3 agotó la espera de extensión. Revisá el desplazador asignado.");
            return;
        }

        altura.Medir();
        carro.Retraer();
        if (!altura.MedicionValida || altura.CuerpoMedido != piezaDelCiclo)
        {
            Fallar("S3 sin lectura válida de la pieza del ciclo.");
            return;
        }

        alturaLeida = true;
        alturaUnidadesUnity = altura.AlturaMedida;
        if (!altura.PiezaValida)
        {
            AlturaFueraDeLimites = true;
            Fallar("S3 midió " + alturaUnidadesUnity.ToString("F3") +
                   " unidades Unity, fuera de los límites configurados.");
            return;
        }

        esperandoRetraer = true;
        segundosEspera = 0f;
    }

    private void LeerColor()
    {
        if (color == null || !color.isActiveAndEnabled)
        {
            Fallar("S4 requiere el sensor de color activo.");
            return;
        }
        color.Medir();
        if (!color.MedicionValida || color.CuerpoMedido != piezaDelCiclo ||
            color.ColorDetectado == SensorColor.ColorPieza.Desconocido)
        {
            Fallar("S4 sin lectura de un color reconocido para la pieza del ciclo.");
            return;
        }
        colorLeido = color.ColorDetectado;
        if (ColorFueraDeAdmision)
        {
            Fallar("S4 detectó rojo. Solo se admiten piezas blancas o negras.");
            return;
        }
        Completar("S4 | Color " + colorLeido);
    }

    private void LeerBrillo()
    {
        brilloLeido = false;
        if (brillo != null && brillo.isActiveAndEnabled)
        {
            brillo.Medir();
            brilloLeido = brillo.MedicionValida && brillo.CuerpoMedido == piezaDelCiclo;
        }
        if (brilloLeido)
        {
            brilloMedido = brillo.BrilloMedido;
            Completar("S5 | Brillo " + brilloMedido.ToString("F3") + " | " + brillo.ResultadoDetectado);
        }
        else
        {
            brilloMedido = 0f;
            Completar("S5 | Sin lectura de brillo");
        }
    }

    private void Completar(string mensaje)
    {
        Debug.Log(mensaje + " | " + piezaDelCiclo.name, this);
        mesa.ConfirmarLectura(parada);
        if (avanzarTrasMedir)
            mesa.Continuar();
    }

    private void Fallar(string motivo)
    {
        alerta = motivo;
        Debug.LogError("Medición detenida. " + motivo, this);
    }
}
