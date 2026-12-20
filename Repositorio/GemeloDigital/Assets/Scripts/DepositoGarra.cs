using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ejecuta una maniobra independiente de depósito, apertura y retorno de la garra.
/// </summary>
/// <remarks>
/// Asociar elevación, cierre y ambos sensores de almacén. Usar únicamente en un montaje separado
/// del control automático. SecuenciaGrua comprueba que este controlador esté desactivado para
/// evitar que dos componentes gobiernen los mismos movimientos.
/// </remarks>
public class DepositoGarra : MonoBehaviour
{
    [Header("Referencias")]
    public ElevacionGarra elevacion;
    public ControlCierreGarra cierre;
    public SensorAlmacen sensorAlmacen1;
    public SensorAlmacen sensorAlmacen2;

    [Header("Orden manual")]
    public bool depositar;

    [Header("Descenso")]
    public float zLimiteInferior = -6.81f;

    [Min(0f)]
    public float descensoExtra = 0.03f;

    [Min(0.001f)]
    public float velocidadVertical = 0.2f;

    [Header("Retorno")]
    [Min(0.001f)]
    public float velocidadHorizontal = 1f;

    [Header("Estado")]
    [SerializeField] private bool ocupado;
    [SerializeField] private string estado = "Esperando";

    private Rigidbody[] grips;
    private readonly Vector3[] anteriores = new Vector3[4];
    private readonly Vector3[] locales = new Vector3[4];

    private readonly WaitForFixedUpdate esperarFisica =
        new WaitForFixedUpdate();

    private void Start()
    {
        if (elevacion == null || cierre == null ||
            sensorAlmacen1 == null || sensorAlmacen2 == null)
        {
            Debug.LogError("Completa las referencias de DepositoGarra.", this);
            enabled = false;
            return;
        }

        ContactoGrip[] contactos =
        {
            cierre.grip01, cierre.grip02,
            cierre.grip03, cierre.grip04
        };

        grips = new Rigidbody[4];

        for (int i = 0; i < 4; i++)
        {
            if (contactos[i] == null ||
                (grips[i] = contactos[i].GetComponent<Rigidbody>()) == null)
            {
                Debug.LogError("Revisa las referencias de los Grip.", this);
                enabled = false;
                return;
            }
        }
    }

    private void Update()
    {
        if (!depositar)
            return;

        depositar = false;

        if (!ocupado)
            StartCoroutine(Depositar());
    }

    /// <summary>
    /// Ejecuta la maniobra independiente desde el descenso hasta el regreso, utilizando el haz del
    /// destino elegido.
    /// </summary>
    private IEnumerator Depositar()
    {
        SensorAlmacen sensor;
        float yDestino;

        switch (elevacion.destinoHorizontal)
        {
            case ElevacionGarra.DestinoHorizontal.Almacen1:
                sensor = sensorAlmacen1;
                yDestino = elevacion.yAlmacen1;
                break;

            case ElevacionGarra.DestinoHorizontal.Almacen2:
                sensor = sensorAlmacen2;
                yDestino = elevacion.yAlmacen2;
                break;

            default:
                estado = "Selecciona un almacen.";
                yield break;
        }

        Rigidbody pieza = cierre.piezaObjetivo;

        // Verifica que exista la union creada al sujetar.
        bool sujeta = false;

        if (pieza != null)
        {
            foreach (FixedJoint junta in pieza.GetComponents<FixedJoint>())
            {
                if (junta.connectedBody == grips[0])
                    sujeta = true;
            }
        }

        if (!sujeta || !sensor.isActiveAndEnabled ||
            elevacion.garra == null || elevacion.garraVer == null)
        {
            estado = "Falta una pieza sujeta o un sensor activo.";
            yield break;
        }

        if (Mathf.Abs(elevacion.garra.localPosition.y - yDestino) > 0.001f ||
            Mathf.Abs(elevacion.garraVer.localPosition.z -
                      elevacion.zRetraido) > 0.001f)
        {
            estado = "Primero llega al almacen con la garra arriba.";
            yield break;
        }

        ocupado = true;

        // Pausa el otro controlador sin desactivarlo:
        // desactivarlo eliminaria la union.
        elevacion.sujetarYElevar = false;
        elevacion.moverHorizontal = false;

        estado = "Bajando hasta detectar la pieza";

        // A partir de aqui, los movimientos se realizan entre
        // pasos de fisica.
        yield return esperarFisica;

        while (true)
        {
            if (pieza == null || !sensor.isActiveAndEnabled)
            {
                estado = "Deposito detenido: pieza o sensor no disponible.";
                ocupado = false;
                yield break;
            }

            sensor.Leer();

            if (sensor.PiezaDetectada == pieza)
                break;

            float zActual = elevacion.garraVer.localPosition.z;

            if (zActual <= zLimiteInferior + 0.0001f)
            {
                estado = "Limite inferior alcanzado sin detectar la pieza.";
                ocupado = false;
                yield break;
            }

            float siguienteZ = Mathf.MoveTowards(
                zActual,
                zLimiteInferior,
                Mathf.Max(0.001f, velocidadVertical) * Time.fixedDeltaTime
            );

            MoverConjunto(elevacion.garra.localPosition.y, siguienteZ);
            yield return esperarFisica;
        }

        estado = "Descenso adicional";

        float zSoltar = Mathf.Max(
            zLimiteInferior,
            elevacion.garraVer.localPosition.z -
            Mathf.Max(0f, descensoExtra)
        );

        while (Mathf.Abs(elevacion.garraVer.localPosition.z - zSoltar)
               > 0.0001f)
        {
            float siguienteZ = Mathf.MoveTowards(
                elevacion.garraVer.localPosition.z,
                zSoltar,
                Mathf.Max(0.001f, velocidadVertical) * Time.fixedDeltaTime
            );

            MoverConjunto(elevacion.garra.localPosition.y, siguienteZ);
            yield return esperarFisica;
        }

        estado = "Soltando y abriendo";

        elevacion.SoltarPieza();

        // Destroy elimina la union al terminar el frame.
        yield return null;
        yield return esperarFisica;

        sensor.RegistrarDeposito(pieza);

        // RestaurarCierre ya ordeno abrir los Grip.
        while (!cierre.Abierta)
            yield return esperarFisica;

        // Evita que el controlador de cierre y este script
        // muevan los mismos cuerpos durante el retorno.
        cierre.enabled = false;

        estado = "Subiendo";

        while (Mathf.Abs(elevacion.garraVer.localPosition.z -
                        elevacion.zRetraido) > 0.0001f)
        {
            float siguienteZ = Mathf.MoveTowards(
                elevacion.garraVer.localPosition.z,
                elevacion.zRetraido,
                Mathf.Max(0.001f, velocidadVertical) * Time.fixedDeltaTime
            );

            MoverConjunto(elevacion.garra.localPosition.y, siguienteZ);
            yield return esperarFisica;
        }

        estado = "Volviendo al reposo";

        while (Mathf.Abs(elevacion.garra.localPosition.y -
                        elevacion.yReposo) > 0.0001f)
        {
            float siguienteY = Mathf.MoveTowards(
                elevacion.garra.localPosition.y,
                elevacion.yReposo,
                Mathf.Max(0.001f, velocidadHorizontal) * Time.fixedDeltaTime
            );

            MoverConjunto(siguienteY, elevacion.zRetraido);
            yield return esperarFisica;
        }

        cierre.cerrar = false;
        cierre.enabled = true;
        cierre.piezaObjetivo = null;

        // Eliminar solo la pieza que acabamos de depositar.
        if (pieza != null)
            Destroy(pieza.gameObject);

        estado = "Deposito terminado";
        ocupado = false;
    }

    private void MoverConjunto(float y, float z)
    {
        Transform vertical = elevacion.garraVer;

        for (int i = 0; i < 4; i++)
        {
            anteriores[i] = grips[i].position;
            locales[i] = vertical.InverseTransformPoint(anteriores[i]);
        }

        Vector3 horizontal = elevacion.garra.localPosition;
        horizontal.y = y;
        elevacion.garra.localPosition = horizontal;

        Vector3 posicionVertical = vertical.localPosition;
        posicionVertical.z = z;
        vertical.localPosition = posicionVertical;

        for (int i = 0; i < 4; i++)
        {
            Vector3 destino = vertical.TransformPoint(locales[i]);

            grips[i].position = anteriores[i];
            grips[i].MovePosition(destino);
        }
    }
}
