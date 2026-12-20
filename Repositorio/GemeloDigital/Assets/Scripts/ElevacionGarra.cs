using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Se ejecuta después del controlador de cierre.
/// <summary>
/// Controla los ejes del pórtico y mantiene la unión de la garra con la pieza durante el traslado.
/// </summary>
/// <remarks>
/// Asignar garra, garraVer y controlCierre. Los destinos horizontales usan Y local y el descenso
/// usa Z local. Consultar EnAlturaSegura, PiezaSujeta y ErrorMovimiento. Las consignas de pulsos se
/// configuran aparte de las coordenadas del modelo.
/// </remarks>
[DefaultExecutionOrder(100)]
public class ElevacionGarra : MonoBehaviour
{
    [Header("Referencias")]
    public ControlCierreGarra controlCierre;
    public Transform garraVer;

    [Header("Orden de prueba")]
    public bool sujetarYElevar;

    [Header("Elevacion")]
    public float zRetraido = -5.113899f;

    [Min(0.001f)]
    public float velocidad = 0.2f;

    [Header("Estado")]
    [SerializeField] private bool piezaSujeta;
    [SerializeField] private bool arriba;

    private Rigidbody[] cuerposGrip;
    private FixedJoint union;
    private bool cierreBloqueado;
    private bool inicializado;
    private bool sujecionAutomatica;
    private Rigidbody objetivoAutomatico;
    [Header("Recogida desde la banda")]
    public float zRecoger = -6.633f;
    [SerializeField] private bool bajandoParaRecoger;
    [SerializeField] private Rigidbody piezaActual;
    [SerializeField] private string errorMovimiento;
    [Header("Depósito en almacén")]
    public float zLimiteDeposito = -6.81f;
    [SerializeField] private bool bajandoParaDepositar;
    [SerializeField] private bool subiendoVacia;
    [SerializeField] private bool liberandoPieza;
    [SerializeField] private float zObjetivoDeposito;
    private FixedJoint unionPorEliminar;
    private bool abrirTrasLiberar;

    public string ErrorMovimiento => errorMovimiento;
    public bool Configurado => inicializado && controlCierre != null &&
        controlCierre.Configurado && garra != null && garraVer != null &&
        controlCierre.transform == garraVer &&
        garraVer.IsChildOf(garra) && zRecoger < zRetraido &&
        velocidad > 0f && velocidadHorizontal > 0f;
    public bool PiezaSujeta => piezaSujeta && piezaActual != null && union != null &&
        cuerposGrip != null && cuerposGrip[0] != null && union.connectedBody == cuerposGrip[0];
    public Rigidbody PiezaActual => PiezaSujeta ? piezaActual : null;
    public bool EnAlturaSegura => garraVer != null &&
        Mathf.Abs(garraVer.localPosition.z - zRetraido) <= 0.0001f;
    public bool EnAlturaRecogida => garraVer != null &&
        Mathf.Abs(garraVer.localPosition.z - zRecoger) <= 0.0001f;
    public bool EnRecogidaHorizontal => garra != null &&
        Mathf.Abs(garra.localPosition.y - yRecoger) <= 0.0001f;
    public bool EnReposo => EnAlturaSegura && garra != null &&
        Mathf.Abs(garra.localPosition.y - yReposo) <= 0.0001f;
    public bool LiberacionCompletada => !piezaSujeta && piezaActual == null &&
        union == null && unionPorEliminar == null && !liberandoPieza;
    public bool EnAlturaDeposito => garraVer != null && !bajandoParaDepositar &&
        Mathf.Abs(garraVer.localPosition.z - zObjetivoDeposito) <= 0.0001f;

    /// <summary>
    /// Compara la posición local con el destino horizontal seleccionado.
    /// </summary>
    public bool EnPosicionHorizontal(DestinoHorizontal destino)
    {
        if (garra == null)
            return false;
        float y;
        switch (destino)
        {
            case DestinoHorizontal.Reposo: y = yReposo; break;
            case DestinoHorizontal.RecogerPieza: y = yRecoger; break;
            case DestinoHorizontal.Almacen1: y = yAlmacen1; break;
            case DestinoHorizontal.Almacen2: y = yAlmacen2; break;
            default: return false;
        }
        return Mathf.Abs(garra.localPosition.y - y) <= 0.0001f;
    }

    private readonly Vector3[] posicionesAnteriores =
        new Vector3[4];

    private readonly Vector3[] posicionesLocales =
        new Vector3[4];

    public enum DestinoHorizontal
    {
        Reposo,
        RecogerPieza,
        Almacen1,
        Almacen2
    }

    [Header("Traslado horizontal")]
    public Transform garra;

    public bool moverHorizontal;

    public DestinoHorizontal destinoHorizontal =
        DestinoHorizontal.Reposo;

    [Min(0.001f)]
    public float velocidadHorizontal = 1f;

    [Header("Posiciones locales en Y")]
    public float yReposo = 6.372123f;
    public float yRecoger = 0.91f;
    public float yAlmacen1 = -5.91f;
    public float yAlmacen2 = -13.31f;

    [Header("Estado horizontal")]
    [SerializeField] private bool enDestinoHorizontal;

    private float ObtenerDestinoY()
    {
        switch (destinoHorizontal)
        {
            case DestinoHorizontal.RecogerPieza:
                return yRecoger;

            case DestinoHorizontal.Almacen1:
                return yAlmacen1;

            case DestinoHorizontal.Almacen2:
                return yAlmacen2;

            default:
                return yReposo;
        }
    }

    private void Start()
    {
        if (controlCierre == null || garraVer == null || garra == null)
        {
            Fallar("Asigna Control Cierre, Garra Ver y Garra.");
            return;
        }

        ContactoGrip[] contactos =
        {
            controlCierre.grip01,
            controlCierre.grip02,
            controlCierre.grip03,
            controlCierre.grip04
        };

        cuerposGrip = new Rigidbody[4];

        for (int i = 0; i < 4; i++)
        {
            if (contactos[i] == null)
            {
                Fallar("Falta asignar un Grip en ControlCierreGarra.");
                return;
            }

            cuerposGrip[i] = contactos[i].GetComponent<Rigidbody>();

            if (cuerposGrip[i] == null ||
                !cuerposGrip[i].isKinematic ||
                cuerposGrip[i].transform.parent != garraVer)
            {
                Fallar(
                    "Cada Grip debe ser hijo directo de GarraVer " +
                    "y tener Rigidbody cinematico."
                );
                return;
            }
        }
        inicializado = true;
        errorMovimiento = "";
    }

    [SerializeField] private MotorPaso horizontal = new MotorPaso();
    [SerializeField] private MotorPaso vertical = new MotorPaso();
    [SerializeField] private bool probarHorizontal, probarVertical;
    public MotorPaso Horizontal => horizontal;
    public MotorPaso Vertical => vertical;
    public string AvisoPrueba { get; private set; }
    public bool PruebaActiva => probarHorizontal || probarVertical || horizontal.EnPrueba || vertical.EnPrueba;

    private void ProbarEjes()
    {
        // Un solo eje manual a la vez. El desplazamiento horizontal exige la altura de reposo.
        if (!Configurado)
        {
            AvisoPrueba = "Revisa Garra, GarraVer y los cuatro grips en Montaje.";
            probarHorizontal = probarVertical = false;
            return;
        }
        AvisoPrueba = null;
        if (!LiberacionCompletada || controlCierre.cerrar || (probarHorizontal && probarVertical))
        {
            AvisoPrueba = "Prueba un eje a la vez, con la garra abierta y sin pieza sujeta.";
            probarHorizontal = probarVertical = false;
        }
        if (probarHorizontal && !EnAlturaSegura)
        {
            AvisoPrueba = "Sube la garra antes de mover el eje horizontal.";
            probarHorizontal = false;
        }
        float y = garra.localPosition.y, z = garraVer.localPosition.z;
        float yMin = Mathf.Min(Mathf.Min(yReposo, yRecoger), Mathf.Min(yAlmacen1, yAlmacen2));
        float yMax = Mathf.Max(Mathf.Max(yReposo, yRecoger), Mathf.Max(yAlmacen1, yAlmacen2));
        if (probarHorizontal && ((horizontal.pulsos > 0 && y <= yMin) || (horizontal.pulsos < 0 && y >= yMax)))
        {
            AvisoPrueba = "Límite horizontal alcanzado. Cambia el signo para regresar.";
            probarHorizontal = false;
        }
        if (probarVertical && ((vertical.pulsos > 0 && z >= zRetraido) || (vertical.pulsos < 0 && z <= zLimiteDeposito)))
        {
            AvisoPrueba = "Límite vertical alcanzado. Los pulsos negativos bajan y los positivos suben.";
            probarVertical = false;
        }
        float h = horizontal.Probar(EjeEstacion.PorticoH, ref probarHorizontal, Time.fixedDeltaTime);
        float v = vertical.Probar(EjeEstacion.PorticoV, ref probarVertical, Time.fixedDeltaTime);
        if (h != 0f || v != 0f)
        {
            BloquearCierre();
            MoverConjuntoVacio(Mathf.Clamp(y - h * velocidadHorizontal, yMin, yMax),
                Mathf.Clamp(z + v * velocidad, zLimiteDeposito, zRetraido));
        }
        else if (!PruebaActiva) RestaurarCierre();
    }

    /// <summary>
    /// Obtiene el sentido de cada tramo a partir de los destinos locales y consulta el permiso de
    /// los motores.
    /// </summary>
    private bool AutorizarEjes(float y, float z)
    {
        float dy = garra.localPosition.y - y;
        float dz = z - garraVer.localPosition.z;
        return (dy == 0f || horizontal.PermitirTramo(EjeEstacion.PorticoH, dy > 0f ? 1 : -1)) &&
               (dz == 0f || vertical.PermitirTramo(EjeEstacion.PorticoV, dz > 0f ? 1 : -1));
    }

    private void FixedUpdate()
    {
        if (!ControlSecuencia.EnAutomatico && PruebaActiva)
        {
            ProbarEjes();
            return;
        }
        // Destroy se completa al final del frame. No abrir ni mover los grips antes.
        if (liberandoPieza)
        {
            if (unionPorEliminar != null)
                return;
            liberandoPieza = false;
            if (abrirTrasLiberar)
            {
                RestaurarCierre();
                controlCierre.Abrir();
            }
            return;
        }
        if (bajandoParaDepositar || subiendoVacia)
        {
            ActualizarMovimientoDeposito();
            return;
        }
        if (!piezaSujeta)
        {
            if (!sujetarYElevar)
            {
                ActualizarMovimientoVacio();
                return;
            }
            if (sujecionAutomatica && (objetivoAutomatico == null ||
                controlCierre.piezaObjetivo != objetivoAutomatico))
            {
                RechazarOrden("Cambió la pieza objetivo antes de crear la unión de la garra.");
                return;
            }

            // Espera a que el cierre confirme los cuatro contactos.
            if (!controlCierre.enabled ||
                !controlCierre.cerrar ||
                !controlCierre.CuatroEnContacto ||
                !controlCierre.CuatroContactosActuales(controlCierre.piezaObjetivo))
            {
                return;
            }

            Rigidbody pieza = controlCierre.piezaObjetivo;

            if (pieza == null || pieza.isKinematic)
            {
                sujetarYElevar = false;
                Debug.LogWarning(
                    "La pieza debe tener un Rigidbody no cinematico.",
                    this
                );
                return;
            }

            // Detiene el controlador de cierre para conservar
            // la apertura alcanzada durante toda la elevacion.
            controlCierre.enabled = false;
            cierreBloqueado = true;

            union = pieza.gameObject.AddComponent<FixedJoint>();
            union.connectedBody = cuerposGrip[0];
            union.breakForce = Mathf.Infinity;
            union.breakTorque = Mathf.Infinity;
            union.enableCollision = false;

            pieza.WakeUp();

            piezaSujeta = true;
            piezaActual = pieza;
            arriba = false;

            Debug.Log("Pieza sujeta. Comienza la elevacion.", this);
        }

        // Si se elimina la pieza o la union, detener el movimiento.
        if (!PiezaSujeta)
        {
            errorMovimiento = "Se perdió la unión de sujeción o la pieza de la grúa.";
            piezaSujeta = false;
            piezaActual = null;
            arriba = false;
            sujetarYElevar = false;
            RestaurarCierre();
            return;
        }

        // Permite pausar la subida sin soltar la pieza.
        if (!sujetarYElevar)
            return;

        Vector3 posicion = garraVer.localPosition;

        // Evaluamos la altura al inicio del paso.
        // El traslado comienza después de completar la subida.
        arriba = Mathf.Abs(posicion.z - zRetraido) <= 0.0001f;
        enDestinoHorizontal = false;

        // Guardamos los cuerpos antes de mover cualquiera de sus padres.
        for (int i = 0; i < 4; i++)
        {
            posicionesAnteriores[i] = cuerposGrip[i].position;

            posicionesLocales[i] = garraVer.InverseTransformPoint(
                posicionesAnteriores[i]
            );
        }

        if (!arriba)
        {
            // Primero terminar la elevacion.
            posicion.z = Mathf.MoveTowards(
                posicion.z,
                zRetraido,
                Mathf.Max(0f, velocidad) * Time.fixedDeltaTime
            );

            if (!AutorizarEjes(garra.localPosition.y, posicion.z)) return;
            garraVer.localPosition = posicion;
        }
        else if (moverHorizontal)
        {
            // Solo trasladar con GarraVer retraida.
            float destinoY = ObtenerDestinoY();

            Vector3 posicionGarra = garra.localPosition;

            posicionGarra.y = Mathf.MoveTowards(
                posicionGarra.y,
                destinoY,
                Mathf.Max(0f, velocidadHorizontal) * Time.fixedDeltaTime
            );

            if (!AutorizarEjes(posicionGarra.y, garraVer.localPosition.z)) return;
            garra.localPosition = posicionGarra;

            enDestinoHorizontal =
                Mathf.Abs(posicionGarra.y - destinoY) <= 0.0001f;
        }

        // El padre mueve la geometria; los Rigidbody reciben
        // su desplazamiento mediante el motor de fisica.
        for (int i = 0; i < 4; i++)
        {
            Vector3 destino =
                garraVer.TransformPoint(posicionesLocales[i]);

            cuerposGrip[i].position = posicionesAnteriores[i];
            cuerposGrip[i].MovePosition(destino);
        }
        arriba = EnAlturaSegura;
    }

    /// <summary>
    /// Comprueba las condiciones de la garra e inicializa el control para aceptar órdenes
    /// automáticas.
    /// </summary>
    public bool PrepararAutomatico()
    {
        if (!isActiveAndEnabled || !Configurado || !LiberacionCompletada)
            return RechazarOrden("Revisá la configuración de la grúa y que comience sin pieza sujeta.");
        moverHorizontal = false;
        sujetarYElevar = false;
        bajandoParaRecoger = false;
        bajandoParaDepositar = false;
        subiendoVacia = false;
        errorMovimiento = "";
        RestaurarCierre();
        sujecionAutomatica = false;
        objetivoAutomatico = null;
        controlCierre.enabled = true;
        controlCierre.piezaObjetivo = null;
        controlCierre.Abrir();
        return true;
    }

    /// <summary>
    /// Solicita el traslado sin carga hasta la posición horizontal de recogida.
    /// </summary>
    public bool IrARecogerVacia()
    {
        if (!isActiveAndEnabled || !Configurado || piezaSujeta || union != null ||
            !EnAlturaSegura || !controlCierre.Abierta)
            return RechazarOrden("La aproximación requiere la garra vacía, abierta y arriba.");
        horizontal.FinTramo();
        errorMovimiento = "";
        sujetarYElevar = false;
        bajandoParaRecoger = false;
        destinoHorizontal = DestinoHorizontal.RecogerPieza;
        moverHorizontal = true;
        enDestinoHorizontal = false;
        BloquearCierre();
        return true;
    }

    /// <summary>
    /// Prepara el descenso sin carga hasta la coordenada local de recogida.
    /// </summary>
    public bool DescenderParaRecoger()
    {
        if (!isActiveAndEnabled || !Configurado || piezaSujeta || union != null ||
            !EnRecogidaHorizontal || !EnAlturaSegura || !controlCierre.Abierta)
            return RechazarOrden("Antes de bajar, la garra debe estar abierta y arriba de la posición de recogida.");
        vertical.FinTramo();
        errorMovimiento = "";
        moverHorizontal = false;
        sujetarYElevar = false;
        bajandoParaRecoger = true;
        BloquearCierre();
        return true;
    }

    /// <summary>
    /// Comprueba la identidad de la pieza y las condiciones de cierre antes de solicitar su
    /// elevación.
    /// </summary>
    public bool SujetarYSubir(Rigidbody pieza)
    {
        if (!isActiveAndEnabled || !Configurado || piezaSujeta || union != null ||
            !EnRecogidaHorizontal || !EnAlturaRecogida ||
            !controlCierre.isActiveAndEnabled || !controlCierre.cerrar ||
            pieza == null || pieza.isKinematic || controlCierre.piezaObjetivo != pieza ||
            !controlCierre.CuatroEnContacto || !controlCierre.CuatroContactosActuales(pieza))
            return RechazarOrden("La elevación requiere cuatro contactos actuales con la pieza del ciclo.");
        vertical.FinTramo();
        errorMovimiento = "";
        bajandoParaRecoger = false;
        moverHorizontal = false;
        sujetarYElevar = true;
        sujecionAutomatica = true;
        objetivoAutomatico = pieza;
        return true;
    }

    /// <summary>
    /// Solicita el movimiento horizontal al almacén seleccionado conservando la pieza sujeta.
    /// </summary>
    public bool TrasladarAlAlmacen(DestinoHorizontal destino, Rigidbody pieza)
    {
        if (!isActiveAndEnabled || !Configurado || !EnAlturaSegura ||
            !PiezaSujeta || PiezaActual != pieza ||
            (destino != DestinoHorizontal.Almacen1 && destino != DestinoHorizontal.Almacen2))
            return RechazarOrden("El traslado al almacén requiere la pieza del ciclo sujeta y arriba.");
        horizontal.FinTramo();
        errorMovimiento = "";
        bajandoParaRecoger = false;
        bajandoParaDepositar = false;
        subiendoVacia = false;
        destinoHorizontal = destino;
        moverHorizontal = true;
        sujetarYElevar = true;
        BloquearCierre();
        return true;
    }

    /// <summary>
    /// Valida el destino vertical y la pieza antes de iniciar el descenso de depósito.
    /// </summary>
    public bool DescenderParaDepositar(float zDestino, Rigidbody pieza)
    {
        if (!isActiveAndEnabled || !Configurado || !PiezaSujeta || PiezaActual != pieza ||
            (destinoHorizontal != DestinoHorizontal.Almacen1 && destinoHorizontal != DestinoHorizontal.Almacen2) ||
            !EnPosicionHorizontal(destinoHorizontal) ||
            float.IsNaN(zDestino) || float.IsInfinity(zDestino) ||
            float.IsNaN(zLimiteDeposito) || float.IsInfinity(zLimiteDeposito) ||
            zLimiteDeposito >= zRetraido || zDestino < zLimiteDeposito ||
            zDestino > garraVer.localPosition.z + 0.0001f)
            return RechazarOrden("Revisá la pieza sujeta, la posición del almacén y el límite Z de depósito.");
        vertical.FinTramo();
        errorMovimiento = "";
        moverHorizontal = false;
        sujetarYElevar = false;
        bajandoParaRecoger = false;
        subiendoVacia = false;
        zObjetivoDeposito = zDestino;
        bajandoParaDepositar = true;
        BloquearCierre();
        return true;
    }

    /// <summary>
    /// Solicita la subida de la garra una vez liberada la carga.
    /// </summary>
    public bool RetraerVacia()
    {
        if (!isActiveAndEnabled || !Configurado || !LiberacionCompletada || !controlCierre.Abierta)
            return RechazarOrden("Antes de retraer, la garra debe estar abierta y haber soltado realmente la pieza.");
        vertical.FinTramo();
        errorMovimiento = "";
        moverHorizontal = false;
        sujetarYElevar = false;
        bajandoParaRecoger = false;
        bajandoParaDepositar = false;
        subiendoVacia = true;
        BloquearCierre();
        return true;
    }

    /// <summary>
    /// Solicita el retorno horizontal de la garra vacía a su posición de reposo.
    /// </summary>
    public bool VolverAlReposoVacia()
    {
        if (!isActiveAndEnabled || !Configurado || !LiberacionCompletada ||
            !EnAlturaSegura || !controlCierre.Abierta)
            return RechazarOrden("El retorno horizontal requiere la garra vacía, abierta y arriba.");
        horizontal.FinTramo();
        errorMovimiento = "";
        bajandoParaRecoger = false;
        bajandoParaDepositar = false;
        subiendoVacia = false;
        sujetarYElevar = false;
        destinoHorizontal = DestinoHorizontal.Reposo;
        moverHorizontal = true;
        BloquearCierre();
        return true;
    }

    private void ActualizarMovimientoDeposito()
    {
        if (!Configurado || !EnPosicionHorizontal(destinoHorizontal))
        {
            RechazarOrden("La grúa perdió su posición horizontal durante el movimiento vertical de depósito.");
            return;
        }
        if ((bajandoParaDepositar && !PiezaSujeta) ||
            (subiendoVacia && (!LiberacionCompletada || !controlCierre.Abierta)))
        {
            RechazarOrden("La sujeción o la apertura no coincide con la orden vertical de depósito.");
            return;
        }
        float destinoZ = bajandoParaDepositar ? zObjetivoDeposito : zRetraido;
        float siguienteZ = Mathf.MoveTowards(garraVer.localPosition.z, destinoZ,
            velocidad * Time.fixedDeltaTime);
        BloquearCierre();
        if (!AutorizarEjes(garra.localPosition.y, siguienteZ)) return;
        MoverConjuntoVacio(garra.localPosition.y, siguienteZ);
        if (Mathf.Abs(siguienteZ - destinoZ) <= 0.0001f)
        {
            bajandoParaDepositar = false;
            if (subiendoVacia)
            {
                subiendoVacia = false;
                RestaurarCierre();
            }
        }
    }

    private void ActualizarMovimientoVacio()
    {
        if (!moverHorizontal && !bajandoParaRecoger)
            return;
        if (!Configurado)
        {
            RechazarOrden("La grúa perdió su configuración durante el movimiento vacío.");
            return;
        }

        float y = garra.localPosition.y;
        float z = garraVer.localPosition.z;
        if (bajandoParaRecoger)
        {
            if (!EnRecogidaHorizontal)
            {
                RechazarOrden("Se perdió la posición horizontal durante el descenso.");
                return;
            }
            z = Mathf.MoveTowards(z, zRecoger, velocidad * Time.fixedDeltaTime);
        }
        else
        {
            if (!EnAlturaSegura)
            {
                RechazarOrden("No se permite trasladar la garra vacía a baja altura.");
                return;
            }
            y = Mathf.MoveTowards(y, ObtenerDestinoY(), velocidadHorizontal * Time.fixedDeltaTime);
        }
        // El cierre permanece bloqueado para que solo este script mueva los Grip.
        BloquearCierre();
        if (!AutorizarEjes(y, z)) return;
        MoverConjuntoVacio(y, z);

        if (bajandoParaRecoger && EnAlturaRecogida)
        {
            bajandoParaRecoger = false;
            RestaurarCierre();
        }
        else if (!bajandoParaRecoger && moverHorizontal &&
                 Mathf.Abs(y - ObtenerDestinoY()) <= 0.0001f)
        {
            moverHorizontal = false;
            enDestinoHorizontal = true;
            RestaurarCierre();
        }
    }

    private void MoverConjuntoVacio(float y, float z)
    {
        for (int i = 0; i < 4; i++)
        {
            posicionesAnteriores[i] = cuerposGrip[i].position;
            posicionesLocales[i] = garraVer.InverseTransformPoint(posicionesAnteriores[i]);
        }
        Vector3 horizontal = garra.localPosition;
        horizontal.y = y;
        garra.localPosition = horizontal;
        Vector3 vertical = garraVer.localPosition;
        vertical.z = z;
        garraVer.localPosition = vertical;
        for (int i = 0; i < 4; i++)
        {
            Vector3 destino = garraVer.TransformPoint(posicionesLocales[i]);
            cuerposGrip[i].position = posicionesAnteriores[i];
            cuerposGrip[i].MovePosition(destino);
        }
    }

    private void BloquearCierre()
    {
        controlCierre.enabled = false;
        cierreBloqueado = true;
    }

    // Pausa órdenes; conserva el FixedJoint y la apertura actual de los Grip.
    /// <summary>
    /// Finaliza los tramos virtuales y bloquea el cierre. La cancelación de los ejes al
    /// deshabilitar el componente se gestiona en OnDisable.
    /// </summary>
    public void PausarMovimiento()
    {
        horizontal.FinTramo();
        vertical.FinTramo();
        moverHorizontal = false;
        sujetarYElevar = false;
        bajandoParaRecoger = false;
        bajandoParaDepositar = false;
        subiendoVacia = false;
        abrirTrasLiberar = false;
        if (controlCierre != null)
            BloquearCierre();
    }

    private bool RechazarOrden(string mensaje)
    {
        errorMovimiento = mensaje;
        PausarMovimiento();
        return false;
    }

    private void RestaurarCierre()
    {
        if (!cierreBloqueado || controlCierre == null)
            return;

        controlCierre.cerrar = false;
        controlCierre.enabled = true;
        cierreBloqueado = false;
    }

    private void OnDisable()
    {
        if (LectorModbusM100.Actual != null)
        {
            LectorModbusM100.Actual.Cancelar(EjeEstacion.PorticoH);
            LectorModbusM100.Actual.Cancelar(EjeEstacion.PorticoV);
        }
        probarHorizontal = probarVertical = false;
        horizontal.FinTramo();
        vertical.FinTramo();
        if (union != null)
            Destroy(union);

        piezaSujeta = false;
        piezaActual = null;
        arriba = false;
        sujetarYElevar = false;
        bajandoParaRecoger = false;
        moverHorizontal = false;
        bajandoParaDepositar = false;
        subiendoVacia = false;
        abrirTrasLiberar = false;

        RestaurarCierre();
    }

    private void Fallar(string mensaje)
    {
        Debug.LogError(mensaje, this);
        errorMovimiento = mensaje;
        enabled = false;
    }

    /// <summary>
    /// Libera la unión con la carga y prepara la apertura de los dedos.
    /// </summary>
    public void SoltarPieza()
    {
        sujetarYElevar = false;
        moverHorizontal = false;
        bajandoParaRecoger = false;
        bajandoParaDepositar = false;
        subiendoVacia = false;
        sujecionAutomatica = false;
        objetivoAutomatico = null;

        if (union != null)
        {
            unionPorEliminar = union;
            Destroy(union);
            union = null;
        }

        piezaSujeta = false;
        piezaActual = null;
        arriba = false;

        liberandoPieza = true;
        abrirTrasLiberar = true;
        BloquearCierre();
    }
}
