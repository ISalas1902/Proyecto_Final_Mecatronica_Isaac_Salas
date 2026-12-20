using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Detecta la superficie de la pieza, aplica la sujeción virtual y conserva la postura relativa
/// durante el traslado.
/// </summary>
/// <remarks>
/// Mantener la boquilla como hija de la placa de unión. Asignar puntoContacto, capasPiezas y las
/// dos posiciones locales. Comprobar ErrorExtension y PiezaActual. La recogida dirigida verifica el
/// Rigidbody esperado y la orientación del contacto antes de sujetar.
/// </remarks>
public class ControlSuccion : MonoBehaviour
{
    [Header("Detección")]
    public Transform puntoContacto;
    public LayerMask capasPiezas;

    [Min(0.0001f)]
    public float toleranciaContacto = 0.005f;

    [Header("Recorrido local")]
    public Vector3 posicionRetraida =
        new Vector3(0f, 0.02f, -0.95f);

    public Vector3 posicionExtendida =
        new Vector3(0f, 0.02f, -2.5f);

    [Min(0.001f)]
    public float velocidad = 0.5f;

    [Header("Órdenes")]
    public bool extender;
    public bool vacioActivo;

    [Header("Estado")]
    [SerializeField] private bool piezaSujeta;
    [SerializeField] private Rigidbody piezaActual;

    private Vector3 desplazamientoPieza;
    private Quaternion rotacionRelativa;
    private bool gravedadAnterior;

    public event System.Action<Rigidbody> ContactoValido;
    public Rigidbody PiezaActual => piezaActual;
    public bool EstaRetraida =>
        Vector3.Distance(transform.localPosition, posicionRetraida) <= 0.001f;

    public string ErrorExtension { get; private set; }
    private bool recogidaDirigida;
    private Rigidbody objetivoRecogida;

    private void Start()
    {
        if (puntoContacto == null || transform.parent == null)
        {
            Debug.LogError(
                "Asigna Punto Contacto y conserva Succion como hija de PlacaUnion.",
                this
            );

            enabled = false;
        }
    }

    private void LateUpdate()
    {
        // Primero actualizamos la pieza con la postura actual del brazo.
        ActualizarPieza();

        if (!vacioActivo && piezaActual != null)
            Soltar();

        Vector3 destino = extender && piezaActual == null
            ? posicionExtendida
            : posicionRetraida;

        Vector3 siguiente = Vector3.MoveTowards(
            transform.localPosition,
            destino,
            velocidad * Time.deltaTime
        );

        Vector3 pasoMundo = transform.parent.TransformVector(
            siguiente - transform.localPosition
        );

        if (recogidaDirigida && !extender)
            LimpiarObjetivo();

        if (recogidaDirigida)
        {
            AvanzarHaciaObjetivo(pasoMundo.magnitude);
            return;
        }

        if (extender && piezaActual == null)
        {
            Vector3 direccion = transform.parent.TransformVector(
                posicionExtendida - posicionRetraida
            ).normalized;

            RaycastHit contacto;

            bool detectada = Physics.Raycast(
                puntoContacto.position,
                direccion,
                out contacto,
                pasoMundo.magnitude + toleranciaContacto,
                capasPiezas,
                QueryTriggerInteraction.Ignore
            );

            if (detectada)
            {
                // Avanzar solo hasta quedar junto a la superficie.
                float avance = Mathf.Clamp(
                    contacto.distance - toleranciaContacto,
                    0f,
                    pasoMundo.magnitude
                );

                transform.position += direccion * avance;

                Rigidbody candidata = contacto.rigidbody;

                // Solo sujetar una pieza dinámica por una cara
                // aproximadamente enfrentada a la ventosa.
                bool superficieValida =
                    Vector3.Dot(contacto.normal, -direccion) >= 0.8f;

                if (superficieValida && candidata != null && !candidata.isKinematic)
                {
                    if (!vacioActivo)
                        ContactoValido?.Invoke(candidata);

                    if (extender && vacioActivo)
                        Sujetar(candidata);
                }

                return;
            }
        }

        transform.localPosition = siguiente;
        ActualizarPieza();
    }

    // La postura del brazo determina qué alojamiento de la bandeja se recoge.
    /// <summary>
    /// Busca la primera pieza accesible desde la boquilla y prepara una extensión dirigida hacia
    /// ella.
    /// </summary>
    public bool IntentarExtenderDetectando(out Rigidbody detectada)
    {
        detectada = null;
        ErrorExtension = null;
        if (!isActiveAndEnabled || puntoContacto == null || transform.parent == null)
            return RechazarExtension("Revisá Punto Contacto y el padre de la boquilla.");

        Physics.SyncTransforms();
        Vector3 recorrido = transform.parent.TransformVector(
            posicionExtendida - posicionRetraida);

        if (!Physics.Raycast(puntoContacto.position, recorrido.normalized,
                             out RaycastHit impacto, recorrido.magnitude + toleranciaContacto,
                             capasPiezas, QueryTriggerInteraction.Ignore))
            return RechazarExtension("No se detectó una pieza debajo de la ventosa en la postura de recogida.");

        Rigidbody candidata = impacto.rigidbody;
        if (candidata == null)
            return RechazarExtension("El collider detectado necesita el Rigidbody de la pieza.");

        if (!IntentarExtenderHacia(candidata))
            return false;

        detectada = candidata;
        return true;
    }

    // En automático sólo se extiende si la pieza esperada está en el recorrido.
    /// <summary>
    /// Autoriza el avance únicamente hacia el cuerpo previsto y conserva la causa de cualquier
    /// rechazo.
    /// </summary>
    public bool IntentarExtenderHacia(Rigidbody objetivo)
    {
        ErrorExtension = null;

        if (!isActiveAndEnabled || puntoContacto == null || transform.parent == null ||
            !puntoContacto.IsChildOf(transform))
            return RechazarExtension("Revisá que Punto Contacto pertenezca a la boquilla.");

        if (objetivo == null || objetivo.isKinematic || piezaActual != null || !EstaRetraida)
            return RechazarExtension("La boquilla debe estar vacía y retraída y la pieza debe ser dinámica.");

        if (capasPiezas.value == 0)
            return RechazarExtension("Capas Piezas está vacía.");

        Physics.SyncTransforms();
        float radioInicio = Mathf.Clamp(toleranciaContacto * 0.25f, 0.00001f, 0.001f);
        if (Physics.CheckSphere(puntoContacto.position, radioInicio, capasPiezas,
                                QueryTriggerInteraction.Ignore))
        {
            return RechazarExtension("La punta ya toca una pieza al terminar la postura. Revisá la postura 2 y la retracción.");
        }

        objetivoRecogida = objetivo;
        if (!LeerTope(out _, out _))
            return false;

        recogidaDirigida = true;
        vacioActivo = false;
        extender = true;
        return true;
    }

    /// <summary>
    /// Comprueba el recorrido libre de la boquilla hasta el cuerpo objetivo antes de dar el
    /// siguiente paso.
    /// </summary>
    private bool LeerTope(out Vector3 direccion, out float avanceLibre)
    {
        Transform padre = transform.parent;
        Vector3 recorrido = padre.TransformVector(posicionExtendida - posicionRetraida);
        direccion = recorrido.normalized;
        avanceLibre = 0f;

        if (objetivoRecogida == null || objetivoRecogida.isKinematic || recorrido.sqrMagnitude < 1e-10f)
            return RechazarExtension("El objetivo ya no está disponible o el recorrido es cero.");

        // Usamos siempre el origen retraído reconstruido en la postura actual.
        Vector3 origen = puntoContacto.position +
                         padre.TransformVector(posicionRetraida - transform.localPosition);
        float largo = recorrido.magnitude;
        Debug.DrawLine(origen, origen + recorrido, Color.cyan);

        if (!Physics.Raycast(origen, direccion, out RaycastHit impacto,
                             largo + toleranciaContacto, capasPiezas,
                             QueryTriggerInteraction.Ignore))
        {
            return RechazarExtension("El recorrido de la punta no alcanza un collider de Capas Piezas.");
        }

        if (impacto.rigidbody != objetivoRecogida)
            return RechazarExtension("El primer collider del recorrido es " + impacto.collider.name +
                                     ". Se esperaba " + objetivoRecogida.name + ".");

        if (Vector3.Dot(impacto.normal, -direccion) < 0.8f)
            return RechazarExtension("La ventosa apunta a un borde o a una cara demasiado inclinada.");

        float recorridoHecho = Vector3.Dot(puntoContacto.position - origen, direccion);
        float distanciaALaCara = impacto.distance - recorridoHecho;
        if (distanciaALaCara < -0.0001f)
            return RechazarExtension("La punta sobrepasó la cara de la pieza. Revisá la postura y Punto Contacto.");

        avanceLibre = Mathf.Max(0f, distanciaALaCara - toleranciaContacto);
        return true;
    }

    private void AvanzarHaciaObjetivo(float paso)
    {
        Physics.SyncTransforms();
        if (!LeerTope(out Vector3 direccion, out float avanceLibre))
            return;

        transform.position += direccion * Mathf.Min(paso, avanceLibre);
        if (avanceLibre > paso)
            return;

        Rigidbody candidata = objetivoRecogida;
        if (!vacioActivo)
            ContactoValido?.Invoke(candidata);

        if (extender && vacioActivo && candidata != null &&
            !candidata.isKinematic && objetivoRecogida == candidata)
            Sujetar(candidata);
    }

    private bool RechazarExtension(string motivo)
    {
        ErrorExtension = motivo;
        LimpiarObjetivo();
        if (piezaActual == null)
        {
            extender = false;
            vacioActivo = false;
        }
        return false;
    }

    private void LimpiarObjetivo()
    {
        recogidaDirigida = false;
        objetivoRecogida = null;
    }

    private void OnDrawGizmosSelected()
    {
        if (transform.parent == null || puntoContacto == null)
            return;

        Transform padre = transform.parent;
        Vector3 origen = puntoContacto.position +
                         padre.TransformVector(posicionRetraida - transform.localPosition);
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(origen, origen + padre.TransformVector(posicionExtendida - posicionRetraida));
        Gizmos.DrawWireSphere(puntoContacto.position, Mathf.Max(0.001f, toleranciaContacto));
    }

    /// <summary>
    /// Guarda la postura relativa y el estado de gravedad para transportar la pieza junto al punto
    /// de contacto.
    /// </summary>
    private void Sujetar(Rigidbody pieza)
    {
        LimpiarObjetivo();
        piezaActual = pieza;
        gravedadAnterior = pieza.useGravity;

        pieza.velocity = Vector3.zero;
        pieza.angularVelocity = Vector3.zero;
        pieza.useGravity = false;
        pieza.isKinematic = true;

        // Conservar dónde y cómo estaba la pieza al tocarla.
        desplazamientoPieza =
            Quaternion.Inverse(puntoContacto.rotation) *
            (pieza.position - puntoContacto.position);

        rotacionRelativa =
            Quaternion.Inverse(puntoContacto.rotation) *
            pieza.rotation;

        piezaSujeta = true;
        extender = false;

        Debug.Log("Pieza sujeta: " + pieza.name, this);
    }

    private void ActualizarPieza()
    {
        if (piezaActual == null)
        {
            piezaSujeta = false;
            return;
        }

        piezaActual.position =
            puntoContacto.position +
            puntoContacto.rotation * desplazamientoPieza;

        piezaActual.rotation =
            puntoContacto.rotation * rotacionRelativa;
    }

    /// <summary>
    /// Desactiva el vacío, devuelve la pieza a dinámica, restablece su gravedad y elimina la
    /// velocidad residual.
    /// </summary>
    public void Soltar()
    {
        LimpiarObjetivo();
        vacioActivo = false;
        extender = false;

        if (piezaActual != null)
        {
            piezaActual.isKinematic = false;
            piezaActual.useGravity = gravedadAnterior;
            piezaActual.velocity = Vector3.zero;
            piezaActual.angularVelocity = Vector3.zero;
            piezaActual.WakeUp();
        }

        piezaActual = null;
        piezaSujeta = false;
    }

    /// <summary>
    /// Activa la extensión y el vacío para buscar contacto en el recorrido de la ventosa.
    /// </summary>
    public void Recoger()
    {
        LimpiarObjetivo();
        ErrorExtension = null;
        vacioActivo = true;
        extender = true;
    }

    private void OnDisable()
    {
        Soltar();
    }
}
