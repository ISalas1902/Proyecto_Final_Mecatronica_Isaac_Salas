using UnityEngine;

/// <summary>
/// Asocia las cinco lecturas de la mesa con la pieza registrada durante la carga.
/// </summary>
/// <remarks>
/// Asignar los cabezales de altura, color y brillo. Los sensores de material y presencia se
/// obtienen de ControlPlataforma. Una lectura válida de altura puede quedar fuera de admisión. S4
/// es auxiliar en esta secuencia. La campaña de pruebas puede exigirlo al evaluar el resultado.
/// </remarks>
[DisallowMultipleComponent]
[RequireComponent(typeof(ControlPlataforma))]
public class MedicionesMesa : MonoBehaviour
{
    public enum MaterialPieza { SinLectura, Metalica, Plastica }

    [Header("Sensores de la mesa")]
    [SerializeField] private SensorAltura altura;
    [SerializeField] private SensorColor color;
    [SerializeField] private SensorClaroOscuro brillo;

    [Header("Avance de S1 a S5 y retorno al pin")]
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

    /// <summary>
    /// Solicita el avance tan pronto como se complete cada lectura.
    /// </summary>
    public void ActivarAvanceAutomatico()
    {
        avanzarTrasMedir = true;
    }

    /// <summary>
    /// Identifica la pieza al cargar la mesa. Mientras haya un ciclo activo rechaza sustituirla por
    /// otro cuerpo.
    /// </summary>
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

    /// <summary>
    /// Borra la identidad y los resultados de la pieza anterior antes de admitir la siguiente.
    /// </summary>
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
                    Completar("Presencia confirmada");
                else
                    Fallar("No se confirmó la presencia de la pieza del ciclo.");
                break;
        }
    }

    /// <summary>
    /// S1 distingue metal de plástico después de comprobar que el cuerpo esperado está en el
    /// volumen de detección.
    /// </summary>
    private void LeerMaterial()
    {
        if (mesa.sensor2 == null ||
            !mesa.sensor2.IntentarLeerMaterial(piezaDelCiclo, out bool esMetal))
        {
            Fallar("Sin lectura. Revisá la presencia de la pieza y la señal del inductivo.");
            return;
        }
        material = esMetal ? MaterialPieza.Metalica : MaterialPieza.Plastica;
        Completar("Material " + (esMetal ? "metálico" : "plástico"));
    }

    /// <summary>
    /// S2 mide una sola vez con el carro extendido. Si la altura es admisible espera la retracción
    /// antes de avanzar.
    /// </summary>
    private void LeerAltura()
    {
        if (altura == null || !altura.isActiveAndEnabled || altura.desplazador == null ||
            !altura.desplazador.isActiveAndEnabled)
        {
            Fallar("Activá el sensor de altura y el desplazador.");
            return;
        }

        MovimientoDesplazador carro = altura.desplazador;
        segundosEspera += Time.fixedDeltaTime;
        if (esperandoRetraer)
        {
            if (carro.EstaRetraido)
                Completar("Lectura de " + alturaUnidadesUnity.ToString("F3") +
                          " unidades Unity | Desplazador retraído");
            else if (segundosEspera >= segundosMaximosDesplazador)
                Fallar("Se agotó la espera de retracción del desplazador.");
            return;
        }

        if (!carro.EstaExtendido)
        {
            if (segundosEspera >= segundosMaximosDesplazador)
                Fallar("Se agotó la espera de extensión. Revisá el desplazador asignado.");
            return;
        }

        altura.Medir();
        carro.Retraer();
        if (!altura.MedicionValida || altura.CuerpoMedido != piezaDelCiclo)
        {
            Fallar("Sin lectura válida de la pieza del ciclo.");
            return;
        }

        alturaLeida = true;
        alturaUnidadesUnity = altura.AlturaMedida;
        if (!altura.PiezaValida)
        {
            AlturaFueraDeLimites = true;
            Fallar("Se midieron " + alturaUnidadesUnity.ToString("F3") +
                   " unidades Unity, fuera de los límites configurados.");
            return;
        }

        esperandoRetraer = true;
        segundosEspera = 0f;
    }

    /// <summary>
    /// S3 verifica el cuerpo y el color reconocido. El rojo se conserva en el registro antes de
    /// detener la inspección.
    /// </summary>
    private void LeerColor()
    {
        if (color == null || !color.isActiveAndEnabled)
        {
            Fallar("Activá el sensor de color.");
            return;
        }
        color.Medir();
        if (!color.MedicionValida || color.CuerpoMedido != piezaDelCiclo ||
            color.ColorDetectado == SensorColor.ColorPieza.Desconocido)
        {
            Fallar("Sin lectura de un color reconocido para la pieza del ciclo.");
            return;
        }
        colorLeido = color.ColorDetectado;
        if (ColorFueraDeAdmision)
        {
            Fallar("Se detectó rojo. Solo se admiten piezas blancas o negras.");
            return;
        }
        Completar("Resultado " + colorLeido);
    }

    /// <summary>
    /// S4 registra el brillo si existe una medida válida sobre la pieza prevista y deja constancia
    /// de su ausencia en caso contrario.
    /// </summary>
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
            Completar("Brillo " + brilloMedido.ToString("F3") + " | " + brillo.ResultadoDetectado);
        }
        else
        {
            brilloMedido = 0f;
            Completar("Sin lectura de brillo");
        }
    }

    /// <summary>
    /// Muestra la estación que tomó la lectura y confirma a la plataforma que puede procesar la
    /// siguiente orden.
    /// </summary>
    private void Completar(string mensaje)
    {
        Debug.Log(EtiquetasEstacion.Etapa(parada.ToString()) + " | " + mensaje + " | " + piezaDelCiclo.name, this);
        mesa.ConfirmarLectura(parada);
        if (avanzarTrasMedir)
            mesa.Continuar();
    }

    /// <summary>
    /// Conserva una alerta identificada con la parada actual e impide que se confirme la lectura.
    /// </summary>
    private void Fallar(string motivo)
    {
        alerta = EtiquetasEstacion.Etapa(parada.ToString()) + " | " + motivo;
        Debug.LogError("Medición detenida. " + alerta, this);
    }
}
