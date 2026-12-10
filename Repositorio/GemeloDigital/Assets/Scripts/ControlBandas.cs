using System.Collections;
using System.Collections.Generic;
using UnityEngine;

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

    [ContextMenu("Avanzar")]
    public void Avanzar()
    {
        if (cintaDePiezas && !ControlSecuencia.EnAutomatico && motor.ConsignaValida)
            motor.pulsos = Mathf.Abs(motor.pulsos);
        enRetroceso = false;
        Encender();
    }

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

    public void Encender()
    {
        encendido = true;
    }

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
