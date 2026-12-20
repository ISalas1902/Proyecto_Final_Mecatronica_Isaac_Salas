using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gira la mesa hasta la referencia, las cuatro paradas angulares y la confirmación capacitiva
/// final.
/// </summary>
/// <remarks>
/// Asignar el pin de referencia, el inductivo S1, el capacitivo S5, el pulsador y los ángulos
/// locales Z en grados. El Rigidbody se configura como cinemático. Si LecturaPendiente está activa,
/// la orden de continuar espera la confirmación de MedicionesMesa. Los nombres Sensor2 a Sensor6
/// son internos.
/// </remarks>
[RequireComponent(typeof(Rigidbody))]
public class ControlPlataforma : MonoBehaviour
{
    /// <summary>
    /// Posiciones de control de la mesa. Conservar su orden y sus nombres para interpretar las
    /// escenas y las trazas de Monte Carlo.
    /// </summary>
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

    /// <summary>
    /// Habilita la espera de una lectura en cada parada de inspección.
    /// </summary>
    public void ActivarMediciones()
    {
        if (usarMediciones)
            return;

        usarMediciones = true;
        LecturaPendiente = esperandoContinuar && etapaActual != Etapa.EnReferencia;
    }

    /// <summary>
    /// Libera la espera solo cuando la confirmación pertenece a la parada actual.
    /// </summary>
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
                        EtiquetasEstacion.Referencia + " | Retorno del pin confirmado.",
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

    /// <summary>
    /// Calcula el recorrido negativo restante alrededor de Z local teniendo en cuenta el cruce
    /// entre cero y 360 grados.
    /// </summary>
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

    /// <summary>
    /// Cierra el tramo y espera la lectura o la orden de continuar. En referencia avisa a los
    /// componentes suscritos.
    /// </summary>
    private void DetenerEnEtapa()
    {
        motor.FinTramo();
        girando = false;
        esperandoContinuar = true;
        LecturaPendiente = usarMediciones && etapaActual != Etapa.EnReferencia;

        Debug.Log(
            "Mesa detenida en " + EtiquetasEstacion.Etapa(etapaActual.ToString()),
            this
        );

        if (etapaActual == Etapa.EnReferencia)
            ReferenciaDeCargaAlcanzada?.Invoke();
    }

    /// <summary>
    /// Solicita marcha. El siguiente paso de física decide si busca el pin o ya está en referencia.
    /// </summary>
    public void Encender()
    {
        encendido = true;
    }

    /// <summary>
    /// Pausa la mesa, cancela la petición del eje y finaliza el tramo activo.
    /// </summary>
    public void Apagar()
    {
        if (encendido && LectorModbusM100.Actual != null) LectorModbusM100.Actual.Cancelar(EjeEstacion.Mesa);
        motor.FinTramo();
        encendido = false;
    }

    /// <summary>
    /// Apaga la mesa y limpia la etapa y las esperas al volver al control manual.
    /// </summary>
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

    /// <summary>
    /// Solicita un avance para el siguiente paso de física. La orden se consume una vez.
    /// </summary>
    public void Continuar()
    {
        continuar = true;
    }
}

/// <summary>
/// Traduce las paradas de la escena y las señales del inventario al lenguaje del operador.
/// Los nombres de las etapas, las marcas y las columnas de los ensayos son independientes.
/// </summary>
public static class EtiquetasEstacion
{
    // Las marcas identifican el canal asociado. El rótulo por sí solo no confirma una lectura del PLC.
    public const string Material = "S1 · Inductivo de material (%M103)";
    public const string Altura = "S2 · Altura";
    public const string ColorPieza = "S3 · Color";
    public const string Brillo = "S4 · Claro/oscuro";
    public const string Presencia = "S5 · Capacitivo de presencia (%M104)";
    public const string Referencia = "Referencia de la mesa (%M108)";
    public const string Entrada = "Fotoeléctrico de entrada del portapiezas (%I0.1.47, %M114)";
    public const string Tope = "Inductivo del tope del portapiezas (%I0.1.19, %M100)";
    public const string Salida = "Fotoeléctrico de salida de la banda de piezas (%M113)";
    public const string Almacen1 = "Haz del almacén 1 (%M115)";
    public const string Almacen2 = "Haz del almacén 2 (%M116)";

    /// <summary>Identifica la parada a partir del enum original. Conserva los demás estados.</summary>
    public static string Etapa(string valor)
    {
        switch (valor)
        {
            case "EsperandoInicioS2": return "Esperando el avance a S1 · Material";
            case nameof(ControlPlataforma.Etapa.Sensor2): return Material;
            case nameof(ControlPlataforma.Etapa.Sensor3): return Altura;
            case nameof(ControlPlataforma.Etapa.Sensor4): return ColorPieza;
            case nameof(ControlPlataforma.Etapa.Sensor5): return Brillo;
            case nameof(ControlPlataforma.Etapa.Sensor6): return Presencia;
            case nameof(ControlPlataforma.Etapa.EnReferencia): return Referencia;
            default: return valor;
        }
    }

    /// <summary>Resuelve las marcas conocidas y conserva el número para canales sin nombre asignado.</summary>
    public static string Canal(int marca)
    {
        switch (marca)
        {
            case 100: return Tope;
            case 103: return Material;
            case 104: return Presencia;
            case 107: return "Fotocélula de opacidad (%M107)";
            case 108: return Referencia;
            case 113: return Salida;
            case 114: return Entrada;
            case 115: return Almacen1;
            case 116: return Almacen2;
            default: return "%M" + marca;
        }
    }

    /// <summary>
    /// Expande los identificadores de recepción al presentar el aviso. La lógica sintética,
    /// el historial y los bloqueos guardados conservan los códigos con los que se generaron.
    /// </summary>
    public static string Mostrar(string mensaje)
    {
        if (string.IsNullOrEmpty(mensaje)) return string.Empty;
        return Etapa(mensaje).Replace("EV-15", Entrada).Replace("EV-01", Tope);
    }
}
