using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Administra el encendido, sentido y desplazamiento visual de cada banda.
/// </summary>
/// <remarks>
/// Asignar el Renderer y distinguir la banda del portapiezas de la banda de piezas. Esta última usa
/// MotorPaso. SignoSentido incorpora la fracción de avance permitida. La velocidad de la textura y
/// la velocidad de arrastre físico se ajustan en componentes distintos.
/// </remarks>
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(Renderer))]
public class ControlBandas : MonoBehaviour
{
    public bool encendido = false;

    [SerializeField] private bool enRetroceso = false;

    [SerializeField] private bool cintaDePiezas;
    [SerializeField] private MotorPaso motor = new MotorPaso();
    private float fraccionManual;
    public MotorPaso Motor => motor;
    public bool EsCintaPiezas => cintaDePiezas;
    /// <summary>
    /// Distingue el transporte de piezas gobernado por pasos de la banda del portapiezas.
    /// </summary>
    internal void ConfigurarCinta(bool piezas) { cintaDePiezas = piezas; }
    public bool EnRetroceso => enRetroceso;
    public float SignoSentido => (enRetroceso ? -1f : 1f) * FraccionAvance;
    private float FraccionAvance
    {
        get
        {
            if (!cintaDePiezas) return 1f;
            return ControlSecuencia.EnAutomatico ? (tramoAutorizado ? 1f : 0f) : fraccionManual;
        }
    }
    private bool tramoAutorizado;

    private void FixedUpdate()
    {
        if (!cintaDePiezas) return;
        if (ControlSecuencia.EnAutomatico)
        {
            tramoAutorizado = encendido && motor.PermitirTramo(EjeEstacion.CintaPiezas, enRetroceso ? -1 : 1);
            if (!encendido) motor.FinTramo();
            return;
        }
        float paso = motor.Probar(EjeEstacion.CintaPiezas, ref encendido, Time.fixedDeltaTime);
        if (paso != 0f) enRetroceso = paso < 0f;
        fraccionManual = Mathf.Abs(paso) / Time.fixedDeltaTime;
    }

    private void OnDisable()
    {
        if (cintaDePiezas && LectorModbusM100.Actual != null)
            LectorModbusM100.Actual.Cancelar(EjeEstacion.CintaPiezas);
        encendido = false;
        motor.FinTramo();
    }

    /// <summary>
    /// Selecciona el sentido de avance y solicita marcha. En la prueba manual adapta el signo de
    /// los pulsos.
    /// </summary>
    [ContextMenu("Avanzar")]
    public void Avanzar()
    {
        if (cintaDePiezas && !ControlSecuencia.EnAutomatico && motor.ConsignaValida)
            motor.pulsos = Mathf.Abs(motor.pulsos);
        enRetroceso = false;
        Encender();
    }

    /// <summary>
    /// Selecciona el sentido inverso y solicita marcha. En prueba manual de la cinta usa pulsos
    /// negativos.
    /// </summary>
    [ContextMenu("Retroceder")]
    public void Retroceder()
    {
        if (cintaDePiezas && !ControlSecuencia.EnAutomatico && motor.ConsignaValida)
            motor.pulsos = -Mathf.Abs(motor.pulsos);
        enRetroceso = true;
        Encender();
    }

    [Header("Velocidad de desplazamiento de la textura")]
    public float velocidad = 0.2f;

    private Material materialBanda;
    private Vector2 desplazamiento;

    private void Awake()
    {
        // Crea una instancia para no modificar otros objetos
        // que utilicen el mismo material.
        materialBanda = GetComponent<Renderer>().material;
        desplazamiento = materialBanda.mainTextureOffset;
    }

    private void Update()
    {
        if (!encendido)
            return;

        desplazamiento.y = Mathf.Repeat(
            desplazamiento.y + velocidad * SignoSentido * Time.deltaTime,
            1f
        );

        materialBanda.mainTextureOffset = desplazamiento;
    }

    /// <summary>
    /// Activa la petición de marcha. La autorización del tramo de piezas se evalúa en el paso de
    /// física.
    /// </summary>
    public void Encender()
    {
        encendido = true;
    }

    /// <summary>
    /// Cancela la marcha de la cinta si procede y termina la autorización del tramo.
    /// </summary>
    [ContextMenu("Apagar")]
    public void Apagar()
    {
        if (encendido && cintaDePiezas && LectorModbusM100.Actual != null)
            LectorModbusM100.Actual.Cancelar(EjeEstacion.CintaPiezas);
        motor.FinTramo();
        encendido = false;
    }

    private void OnDestroy()
    {
        if (materialBanda != null)
            Destroy(materialBanda);
    }
}
