using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class ControlPlataforma : MonoBehaviour
{
    public enum Etapa
    {
        Reposo,
        BuscandoReferencia,
        EnReferencia,
        Sensor2,
        Sensor3,
        Sensor4,
        Sensor5,
        Sensor6,
        RegresoAlPin,
        Finalizado
    }

    [Header("Referencias")]
    public SensorPinPlataforma sensorPin;
    public SensorInductivo sensor2;
    public SensorCapacitivo sensor6;
    public Transform pulsador;

    [Header("Control manual")]
    public bool encendido;
    public bool continuar;

    [Min(0f)]
    public float velocidadGrados = 10f;

    [Header("Angulos locales Z")]
    public float anguloSensor2 = -86.2f;
    public float anguloSensor3 = -132.5f;
    public float anguloSensor4 = -178.9f;
    public float anguloSensor5 = -221.3f;

    [Header("Pulsador")]
    public float zApagado = 95f;
    public float zEncendido = 100f;

    [Header("Estado - solo observar")]
    [SerializeField] private Etapa etapaActual = Etapa.Reposo;
    [SerializeField] private bool girando;
    [SerializeField] private bool esperandoContinuar;
    [SerializeField] private float gradosRestantes;

    [SerializeField] private MotorPaso motor = new MotorPaso();
    [SerializeField] private bool probarGiro;
    public MotorPaso Motor => motor;
    public bool PruebaActiva => probarGiro || motor.EnPrueba;
    private Rigidbody cuerpo;
    private Vector3 rotacionInicialPulsador;
    private bool encendidoAnterior;
    private bool pinLibreObservado, pinPlantaLibre;

    public bool EnReferenciaParaCarga =>
        encendido && etapaActual == Etapa.EnReferencia && esperandoContinuar;

    public event System.Action ReferenciaDeCargaAlcanzada;
    public Etapa EtapaActual => etapaActual;
    public bool LecturaPendiente { get; private set; }
    private bool usarMediciones;

    public void ActivarMediciones()
    {
        if (usarMediciones)
            return;

        usarMediciones = true;
        LecturaPendiente = esperandoContinuar && etapaActual != Etapa.EnReferencia;
    }

    public void ConfirmarLectura(Etapa parada)
    {
        if (esperandoContinuar && etapaActual == parada)
            LecturaPendiente = false;
    }

    private void Awake()
    {
        if (sensor2 != null) sensor2.ConfigurarEntrada(103);
        cuerpo = GetComponent<Rigidbody>();
        cuerpo.useGravity = false;
        cuerpo.isKinematic = true;

        if (pulsador != null)
            rotacionInicialPulsador = pulsador.localEulerAngles;
    }

    public bool SensoresConfigurados => sensorPin != null && sensorPin.Configurado &&
        sensor2 != null && sensor6 != null && sensorPin.isActiveAndEnabled &&
        sensor2.isActiveAndEnabled && sensor6.isActiveAndEnabled;

    private void Update()
    {
        if (pulsador == null)
            return;

        Vector3 rotacion = rotacionInicialPulsador;
        rotacion.z = encendido ? zEncendido : zApagado;
        pulsador.localRotation = Quaternion.Euler(rotacion);
    }

    private void FixedUpdate()
    {
        girando = false;
        if (!ControlSecuencia.EnAutomatico && (probarGiro || motor.EnPrueba))
        {
            float paso = motor.Probar(EjeEstacion.Mesa, ref probarGiro, Time.fixedDeltaTime);
            if (paso != 0f) AplicarGiro(paso * velocidadGrados);
            return;
        }

        bool nuevoEncendido = encendido && !encendidoAnterior;
        encendidoAnterior = encendido;

        // Consumir la orden una sola vez.
        bool ordenContinuar = continuar;
        continuar = false;

        if (!SensoresConfigurados) return;

        bool pinDetectado = sensorPin.Leer();

        // Apagar pausa la etapa actual.
        if (!encendido)
            return;

        if (nuevoEncendido &&
            (etapaActual == Etapa.Reposo ||
             etapaActual == Etapa.Finalizado))
        {
            esperandoContinuar = false;

            if (pinDetectado)
            {
                etapaActual = Etapa.EnReferencia;
                DetenerEnEtapa();
            }
            else
            {
                etapaActual = Etapa.BuscandoReferencia;
            }

            return;
        }

        if (esperandoContinuar)
        {
            if (ordenContinuar && !LecturaPendiente)
                AvanzarEtapa();

            return;
        }

        switch (etapaActual)
        {
            case Etapa.BuscandoReferencia:
                if (pinDetectado)
                {
                    etapaActual = Etapa.EnReferencia;
                    DetenerEnEtapa();
                }
                else
                {
                    GirarPaso();
                }
                break;

            case Etapa.Sensor2:
            case Etapa.Sensor3:
            case Etapa.Sensor4:
            case Etapa.Sensor5:
                MoverHastaAngulo();
                break;

            case Etapa.Sensor6:
                if (usarMediciones && ControlSecuencia.EnAutomatico ? sensor6.PresenciaLocal : sensor6.PiezaDetectada)
                    DetenerEnEtapa();
                else
                    GirarPaso();
                break;

            case Etapa.RegresoAlPin:
                // Cada fuente confirma su propio tránsito libre → ocupado.
                bool plantaValida = sensorPin.LeerPinPlanta(out bool pinPlanta);
                if (!sensorPin.PinLocal) pinLibreObservado = true;
                if (plantaValida && !pinPlanta) pinPlantaLibre = true;
                if ((sensorPin.PinLocal && pinLibreObservado) || (plantaValida && pinPlanta && pinPlantaLibre))
                {
                    motor.FinTramo();
                    etapaActual = Etapa.Finalizado;

                    Debug.Log(
                        "Ciclo terminado: pin en referencia.",
                        this
                    );
                }
                else
                {
                    GirarPaso();
                }
                break;
        }
    }

    private void AvanzarEtapa()
    {
        esperandoContinuar = false;

        switch (etapaActual)
        {
            case Etapa.EnReferencia:
                PrepararAngulo(Etapa.Sensor2, anguloSensor2);
                break;

            case Etapa.Sensor2:
                PrepararAngulo(Etapa.Sensor3, anguloSensor3);
                break;

            case Etapa.Sensor3:
                PrepararAngulo(Etapa.Sensor4, anguloSensor4);
                break;

            case Etapa.Sensor4:
                PrepararAngulo(Etapa.Sensor5, anguloSensor5);
                break;

            case Etapa.Sensor5:
                etapaActual = Etapa.Sensor6;
                break;

            case Etapa.Sensor6:
                etapaActual = Etapa.RegresoAlPin;
                pinLibreObservado = !sensorPin.PinLocal;
                pinPlantaLibre = sensorPin.LeerPinPlanta(out bool pinPlanta) && !pinPlanta;
                break;
        }
    }

    private void PrepararAngulo(Etapa siguiente, float objetivoZ)
    {
        etapaActual = siguiente;

        Quaternion rotacionLocal = cuerpo.rotation;

        if (transform.parent != null)
        {
            rotacionLocal =
                Quaternion.Inverse(transform.parent.rotation) *
                cuerpo.rotation;
        }

        float actualZ = rotacionLocal.eulerAngles.z;

        // Distancia angular en sentido negativo, incluyendo 0/360.
        gradosRestantes = Mathf.Repeat(actualZ - objetivoZ, 360f);

        if (gradosRestantes < 0.01f ||
            gradosRestantes > 359.99f)
        {
            gradosRestantes = 0f;
        }
    }

    private void MoverHastaAngulo()
    {
        // La última orden de movimiento ya se aplicó
        // en el paso de física anterior.
        if (gradosRestantes <= 0f)
        {
            DetenerEnEtapa();
            return;
        }

        float paso = Mathf.Min(
            Mathf.Max(0f, velocidadGrados) * Time.fixedDeltaTime,
            gradosRestantes
        );

        if (Girar(paso))
            gradosRestantes = Mathf.Max(0f, gradosRestantes - paso);
    }

    private void GirarPaso()
    {
        Girar(
            Mathf.Max(0f, velocidadGrados) * Time.fixedDeltaTime
        );
    }

    private bool Girar(float grados)
    {
        if (grados <= 0f || !motor.PermitirTramo(EjeEstacion.Mesa, 1)) return false;
        AplicarGiro(grados);
        return true;
    }

    private void AplicarGiro(float grados)
    {
        Quaternion paso =
            Quaternion.AngleAxis(-grados, Vector3.forward);

        cuerpo.MoveRotation(cuerpo.rotation * paso);
        girando = true;
    }

    private void DetenerEnEtapa()
    {
        motor.FinTramo();
        girando = false;
        esperandoContinuar = true;
        LecturaPendiente = usarMediciones && etapaActual != Etapa.EnReferencia;

        Debug.Log(
            "Plataforma detenida en: " + etapaActual,
            this
        );

        if (etapaActual == Etapa.EnReferencia)
            ReferenciaDeCargaAlcanzada?.Invoke();
    }

    public void Encender()
    {
        encendido = true;
    }

    public void Apagar()
    {
        if (encendido && LectorModbusM100.Actual != null) LectorModbusM100.Actual.Cancelar(EjeEstacion.Mesa);
        motor.FinTramo();
        encendido = false;
    }

    internal void DejarEnReposo()
    {
        Apagar();
        encendidoAnterior = continuar = esperandoContinuar = LecturaPendiente = false;
        etapaActual = Etapa.Reposo;
    }

    private void OnDisable()
    {
        if (LectorModbusM100.Actual != null) LectorModbusM100.Actual.Cancelar(EjeEstacion.Mesa);
        probarGiro = false;
        motor.FinTramo();
    }

    public void Continuar()
    {
        continuar = true;
    }
}
