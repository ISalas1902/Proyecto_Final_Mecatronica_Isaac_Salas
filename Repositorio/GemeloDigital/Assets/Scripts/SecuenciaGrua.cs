using UnityEngine;

// Decide las órdenes; ElevacionGarra y ControlCierreGarra ejecutan los movimientos.
/// <summary>
/// Clasifica la pieza, coordina la recogida con la garra y confirma el depósito antes del retorno.
/// </summary>
/// <remarks>
/// Vincular la inspección, ElevacionGarra, los dos haces y los dos apoyos de almacén. Mantener
/// DepositoGarra desactivado durante esta secuencia. Comparar AlmacenAsignado, PiezaDelCiclo y los
/// contadores. El cruce del haz por sí solo no confirma el depósito.
/// </remarks>
[DefaultExecutionOrder(200)]
[DisallowMultipleComponent]
public class SecuenciaGrua : MonoBehaviour
{
    /// <summary>
    /// Estados del pórtico desde la espera de pieza hasta el retorno. Los intervalos del enum
    /// delimitan las fases del depósito.
    /// </summary>
    public enum EstadoGrua
    {
        EsperandoPieza,
        PreparandoGarra,
        Acercando,
        Bajando,
        Cerrando,
        EsperandoSujecion,
        Elevando,
        PiezaElevada,
        Alerta,
        TrasladandoAlmacen,
        BajandoAlmacen,
        DescensoFinal,
        Liberando,
        EsperandoApertura,
        ConfirmandoDeposito,
        RetraiendoVacia,
        VolviendoReposo,
        Finalizado
    }

    [Header("Referencias")]
    [SerializeField] private SecuenciaInspeccion inspeccion;
    [SerializeField] private ElevacionGarra elevacion;
    [Header("Almacenes")]
    [SerializeField] private SensorAlmacen sensorAlmacen1;
    [SerializeField] private SensorAlmacen sensorAlmacen2;
    [SerializeField] private SensorApoyoAlmacen apoyoAlmacen1;
    [SerializeField] private SensorApoyoAlmacen apoyoAlmacen2;
    [Tooltip("Descenso en Z local después de detectar la pieza en el haz. Se limita por Z Limite Deposito.")]
    [Min(0f)] [SerializeField] private float descensoExtra = 0.03f;
    [Min(0.02f)] [SerializeField] private float segundosConfirmacionDeposito = 0.25f;
    [Min(0.001f)] [SerializeField] private float velocidadMaximaDeposito = 0.05f;
    [Min(0.001f)] [SerializeField] private float giroMaximoDeposito = 0.2f;
    [Header("Clasificación antes del traslado")]
    [SerializeField] private ConfiguracionClasificacion configuracionAlmacenes =
        new ConfiguracionClasificacion();
    [Header("Esperas")]
    [Min(1f)] [SerializeField] private float segundosMaximosPorPaso = 45f;
    [Min(0.02f)] [SerializeField] private float segundosConfirmacionArriba = 0.2f;
    [Header("Estado - solo observar")]
    [SerializeField] private EstadoGrua estado = EstadoGrua.EsperandoPieza;
    [SerializeField] private Rigidbody piezaDelCiclo;
    [SerializeField] private string alerta;
    [SerializeField] private float tiempoArriba;
    [SerializeField] private string configuracionAplicada;
    [SerializeField] private Rigidbody piezaClasificada;
    [SerializeField] private ConfiguracionClasificacion.Categoria categoria;
    [SerializeField] private ConfiguracionClasificacion.Almacen almacenAsignado;
    [SerializeField] private SensorAlmacen almacenDestino;
    [SerializeField] private bool deteccionEnAlmacen;
    [SerializeField] private bool depositoRegistrado;
    [SerializeField] private float tiempoDepositoEstable;
    private SensorApoyoAlmacen apoyoDestino;
    private ElevacionGarra.DestinoHorizontal destinoGrua;

    private bool preparado;
    private float limitePaso;
    private ControlCierreGarra cierre;
    private ControlSecuencia control;
    private MedicionesMesa mediciones;
    private ConfiguracionClasificacion configuracionDelCiclo;
    public SecuenciaInspeccion Inspeccion => inspeccion;
    public ElevacionGarra Elevacion => elevacion;
    public Rigidbody PiezaDelCiclo => piezaDelCiclo;
    public ConfiguracionClasificacion.Almacen AlmacenAsignado => almacenAsignado;
    internal ConfiguracionClasificacion.Categoria CategoriaAsignada => categoria;
    public bool CicloTerminado => estado == EstadoGrua.Finalizado && depositoRegistrado;
    public bool PiezaApoyadaEnAlmacen => apoyoDestino != null && apoyoDestino.ContienePieza(piezaDelCiclo);
    public bool ConfiguracionBloqueada => configuracionDelCiclo != null;
    public string ErrorConfiguracion => configuracionAlmacenes != null
        ? configuracionAlmacenes.Validar() : "Falta la configuración de almacenes.";
    public string DistribucionAlmacenes => configuracionDelCiclo != null
        ? configuracionDelCiclo.Descripcion
        : (configuracionAlmacenes != null ? configuracionAlmacenes.Descripcion : "Sin configuración");
    public bool PreparadaParaIniciar => preparado && isActiveAndEnabled &&
        estado == EstadoGrua.EsperandoPieza && string.IsNullOrEmpty(alerta) &&
        string.IsNullOrEmpty(ValidarAlmacenes());
    public bool PiezaListaParaTraslado => isActiveAndEnabled && estado == EstadoGrua.PiezaElevada &&
        elevacion != null && elevacion.isActiveAndEnabled && elevacion.EnAlturaSegura &&
        piezaDelCiclo != null && elevacion.PiezaActual == piezaDelCiclo &&
        piezaClasificada == piezaDelCiclo && almacenAsignado != ConfiguracionClasificacion.Almacen.SinAsignar;

    /// <summary>
    /// Comprueba que cada almacén tenga haz y apoyo propios, que los destinos estén separados y que
    /// los límites sean válidos.
    /// </summary>
    public string ValidarAlmacenes()
    {
        if (sensorAlmacen1 == null || sensorAlmacen2 == null || sensorAlmacen1 == sensorAlmacen2 ||
            !sensorAlmacen1.isActiveAndEnabled || !sensorAlmacen2.isActiveAndEnabled ||
            !sensorAlmacen1.Configurado || !sensorAlmacen2.Configurado)
            return "Asigná los dos SensorAlmacen activos, con sus haces y la capa de piezas configurados.";
        if (apoyoAlmacen1 == null || apoyoAlmacen2 == null || apoyoAlmacen1 == apoyoAlmacen2 ||
            !apoyoAlmacen1.isActiveAndEnabled || !apoyoAlmacen2.isActiveAndEnabled ||
            !apoyoAlmacen1.Configurado || !apoyoAlmacen2.Configurado ||
            apoyoAlmacen1.superficie == apoyoAlmacen2.superficie)
            return "Asigná un SensorApoyoAlmacen a la superficie física de cada almacén. Deben ser superficies distintas.";
        if (elevacion == null || !EsFinito(elevacion.zLimiteDeposito) ||
            elevacion.zLimiteDeposito >= elevacion.zRetraido ||
            !EsFinito(elevacion.yAlmacen1) || !EsFinito(elevacion.yAlmacen2) ||
            Mathf.Abs(elevacion.yAlmacen1 - elevacion.yAlmacen2) < 0.001f)
            return "Revisá las posiciones Y de los almacenes y Z Limite Deposito en ElevacionGarra.";
        if (!EsFinito(descensoExtra) || descensoExtra < 0f ||
            !EsFinito(segundosConfirmacionDeposito) || segundosConfirmacionDeposito <= 0f ||
            !EsFinito(velocidadMaximaDeposito) || velocidadMaximaDeposito <= 0f ||
            !EsFinito(giroMaximoDeposito) || giroMaximoDeposito <= 0f)
            return "Revisá el descenso adicional y los límites de confirmación del depósito.";
        return "";
    }

    private static bool EsFinito(float valor)
    {
        return !float.IsNaN(valor) && !float.IsInfinity(valor);
    }

    public EstadoGrua Etapa => estado;
    private string etapaDetenida;
    public string EtapaVisible => estado == EstadoGrua.Alerta ? etapaDetenida : estado.ToString();
    public string AlertaOperador => alerta;
    public int Total1 => sensorAlmacen1 != null ? sensorAlmacen1.PiezasDepositadas : 0;
    public int Total2 => sensorAlmacen2 != null ? sensorAlmacen2.PiezasDepositadas : 0;
    public ConfiguracionClasificacion Regla => configuracionDelCiclo ?? configuracionAlmacenes;

    /// <summary>
    /// Comprueba reposo, apertura, consignas de ambos ejes y disponibilidad del control de
    /// elevación.
    /// </summary>
    internal bool ListaParaAuto()
    {
        return PreparadaParaIniciar && elevacion.EnReposo && elevacion.LiberacionCompletada &&
            !elevacion.PruebaActiva && elevacion.Horizontal.ConsignaValida && elevacion.Vertical.ConsignaValida &&
            cierre != null && !cierre.cerrar && elevacion.PrepararAutomatico();
    }

    private void Awake()
    {
        control = GetComponent<ControlSecuencia>();
        if (sensorAlmacen1 != null) sensorAlmacen1.ConfigurarEntrada(115);
        if (sensorAlmacen2 != null) sensorAlmacen2.ConfigurarEntrada(116);
    }

    // El botón central valida y fija las opciones antes de encender los motores.
    /// <summary>
    /// Valida y copia la regla antes de pedir el arranque al control general. Descarta la copia si
    /// el inicio se rechaza.
    /// </summary>
    public void IniciarSistemaConfigurado()
    {
        if (!Application.isPlaying || control == null || control.SistemaIniciado ||
            !PreparadaParaIniciar)
            return;
        string error = ErrorConfiguracion;
        if (!string.IsNullOrEmpty(error))
        {
            Debug.LogWarning("No se puede iniciar. " + EtiquetasEstacion.Mostrar(error), this);
            return;
        }
        FijarConfiguracion();
        control.IniciarSistema();
        if (!control.SistemaIniciado)
        {
            configuracionDelCiclo = null;
            configuracionAplicada = "";
        }
    }

    private void FijarConfiguracion()
    {
        configuracionDelCiclo = configuracionAlmacenes.Copiar();
        configuracionAplicada = configuracionDelCiclo.Descripcion;
        Debug.Log("Configuración del ciclo: " + configuracionAplicada, this);
    }

    internal bool PuedeRearmar => CicloTerminado && isActiveAndEnabled &&
        elevacion != null && elevacion.isActiveAndEnabled && elevacion.EnReposo &&
        elevacion.LiberacionCompletada && cierre != null && cierre.Abierta;

    /// <summary>
    /// Limpia el destino y las referencias de la pieza para el siguiente ciclo.
    /// </summary>
    internal void RearmarTrasDeposito()
    {
        LimpiarDatosCiclo();
    }

    /// <summary>
    /// Cierra la participación del pórtico en la secuencia automática.
    /// </summary>
    internal void TerminarAutomatico()
    {
        configuracionDelCiclo = null;
        configuracionAplicada = "";
        LimpiarDatosCiclo();
    }

    private void LimpiarDatosCiclo()
    {
        piezaDelCiclo = null;
        alerta = "";
        tiempoArriba = 0f;
        piezaClasificada = null;
        categoria = ConfiguracionClasificacion.Categoria.SinClasificar;
        almacenAsignado = ConfiguracionClasificacion.Almacen.SinAsignar;
        almacenDestino = null;
        apoyoDestino = null;
        deteccionEnAlmacen = false;
        depositoRegistrado = false;
        tiempoDepositoEstable = 0f;
        estado = EstadoGrua.EsperandoPieza;
    }

    private void Start()
    {
        LimpiarDatosCiclo();
        mediciones = inspeccion != null ? inspeccion.GetComponent<MedicionesMesa>() : null;
        cierre = elevacion != null ? elevacion.controlCierre : null;
        preparado = control != null && inspeccion != null && mediciones != null &&
            elevacion != null && elevacion.Configurado && cierre != null;
        foreach (DepositoGarra deposito in FindObjectsOfType<DepositoGarra>())
        {
            if (deposito.isActiveAndEnabled && deposito.elevacion == elevacion)
            {
                preparado = false;
                alerta = "Desactiva DepositoGarra antes de usar SecuenciaGrua.";
            }
        }
        if (!preparado && string.IsNullOrEmpty(alerta))
            alerta = "Revisa Inspección y Elevación en el montaje de SecuenciaGrua.";
    }

    private void FixedUpdate()
    {
        if (!preparado || estado == EstadoGrua.Alerta || estado == EstadoGrua.Finalizado)
            return;
        if (control == null || !control.isActiveAndEnabled)
        {
            Fallar("Se perdió o desactivó ControlSecuencia.");
            return;
        }
        if (!control.SistemaIniciado)
            return;
        // También validar si otro script invocó directamente IniciarSistema().
        if (configuracionDelCiclo == null)
        {
            string error = ErrorConfiguracion;
            if (!string.IsNullOrEmpty(error))
            {
                Fallar(error);
                return;
            }
            FijarConfiguracion();
        }
        if (inspeccion == null || !inspeccion.isActiveAndEnabled ||
            elevacion == null || !elevacion.isActiveAndEnabled || !elevacion.Configurado ||
            cierre == null || !cierre.gameObject.activeInHierarchy)
        {
            Fallar("Se desactivó o perdió un componente necesario de la grúa o la mesa.");
            return;
        }
        if (!string.IsNullOrEmpty(inspeccion.Alerta) || !string.IsNullOrEmpty(elevacion.ErrorMovimiento))
        {
            Fallar("Revisá la alerta de la mesa o de ElevacionGarra. " +
                inspeccion.Alerta + " " + elevacion.ErrorMovimiento);
            return;
        }
        string errorAlmacenes = ValidarAlmacenes();
        if (!string.IsNullOrEmpty(errorAlmacenes))
        {
            Fallar(errorAlmacenes);
            return;
        }

        if (estado == EstadoGrua.EsperandoPieza)
        {
            if (inspeccion.EnTransitoDeBanda && (inspeccion.PiezaDelCiclo == null ||
                !inspeccion.PiezaDelCiclo.gameObject.activeInHierarchy)) return;
            if (!ActualizarClasificacion())
                return;
            if (!inspeccion.PiezaListaParaGrua)
                return;
            if (piezaClasificada == null || piezaClasificada != inspeccion.PiezaDelCiclo ||
                almacenAsignado == ConfiguracionClasificacion.Almacen.SinAsignar)
            {
                Fallar("La pieza llegó a la grúa sin una clasificación válida de este ciclo.");
                return;
            }
            if (!elevacion.EnReposo || elevacion.PiezaSujeta)
            {
                Fallar("La grúa debe comenzar vacía, arriba y en su posición de reposo.");
                return;
            }
            if (!inspeccion.IntentarEntregarControlAGrua(out Rigidbody pieza))
                return;
            piezaDelCiclo = pieza;
            if (piezaDelCiclo != piezaClasificada)
            {
                Fallar("La pieza entregada a la grúa no coincide con la pieza clasificada.");
                return;
            }
            cierre.enabled = true;
            cierre.Abrir();
            CambiarEstado(EstadoGrua.PreparandoGarra);
            return;
        }

        if (piezaDelCiclo == null || piezaClasificada != piezaDelCiclo ||
            inspeccion.PiezaDelCiclo != piezaDelCiclo ||
            !inspeccion.GestionadaPorGrua || !inspeccion.BandaPiezasDetenida ||
            !inspeccion.BrazoRetiradoDeBanda)
        {
            Fallar("Se perdió la pieza del ciclo, la banda dejó de estar detenida o el brazo volvió a la zona de entrega.");
            return;
        }
        if (estado != EstadoGrua.PiezaElevada && Time.fixedTime >= limitePaso)
        {
            Fallar("Se agotó el tiempo de espera en " + estado + ".");
            return;
        }
        if (estado != EstadoGrua.PreparandoGarra && cierre.piezaObjetivo != piezaDelCiclo)
        {
            Fallar("La pieza objetivo del cierre cambió durante la recogida.");
            return;
        }
        if (estado == EstadoGrua.PreparandoGarra || estado == EstadoGrua.Acercando ||
            estado == EstadoGrua.Bajando ||
            (estado == EstadoGrua.Cerrando && !cierre.CuatroContactosActuales(piezaDelCiclo)) ||
            (estado == EstadoGrua.EsperandoSujecion && !elevacion.PiezaSujeta))
        {
            if (!inspeccion.PiezaPresenteEnSalida)
            {
                Fallar("La pieza dejó su posición en la banda antes de confirmar la sujeción. Revisá la salida (%M113) y el apoyo.");
                return;
            }
        }
        if (estado >= EstadoGrua.TrasladandoAlmacen && estado <= EstadoGrua.VolviendoReposo)
        {
            ActualizarDeposito();
            return;
        }

        switch (estado)
        {
            case EstadoGrua.PreparandoGarra:
                if (!cierre.isActiveAndEnabled)
                {
                    Fallar("El cierre debe estar activo mientras abre la garra.");
                    return;
                }
                if (!cierre.Abierta)
                    break;
                if (!cierre.PrepararPieza(piezaDelCiclo) || !elevacion.IrARecogerVacia())
                {
                    Fallar("No se pudo preparar la aproximación. " + elevacion.ErrorMovimiento);
                    return;
                }
                CambiarEstado(EstadoGrua.Acercando);
                break;

            case EstadoGrua.Acercando:
                if (!elevacion.EnRecogidaHorizontal)
                    break;
                if (!elevacion.DescenderParaRecoger())
                {
                    Fallar(elevacion.ErrorMovimiento);
                    return;
                }
                CambiarEstado(EstadoGrua.Bajando);
                break;

            case EstadoGrua.Bajando:
                if (!elevacion.EnAlturaRecogida)
                    break;
                if (!cierre.isActiveAndEnabled)
                {
                    Fallar("El control de elevación no liberó el cierre al terminar el descenso.");
                    return;
                }
                cierre.Cerrar();
                CambiarEstado(EstadoGrua.Cerrando);
                break;

            case EstadoGrua.Cerrando:
                if (!cierre.isActiveAndEnabled || cierre.FalloCierre)
                {
                    Fallar("No se consiguieron los cuatro contactos de la garra. Revisá los grips y la altura de recogida.");
                    return;
                }
                if (!cierre.CuatroEnContacto || !cierre.CuatroContactosActuales(piezaDelCiclo))
                    break;
                if (!elevacion.SujetarYSubir(piezaDelCiclo))
                {
                    Fallar(elevacion.ErrorMovimiento);
                    return;
                }
                CambiarEstado(EstadoGrua.EsperandoSujecion);
                break;

            case EstadoGrua.EsperandoSujecion:
                if (!elevacion.PiezaSujeta)
                    break;
                if (elevacion.PiezaActual != piezaDelCiclo)
                {
                    Fallar("La unión de la garra corresponde a otra pieza.");
                    return;
                }
                CambiarEstado(EstadoGrua.Elevando);
                break;

            case EstadoGrua.Elevando:
                if (elevacion.PiezaActual != piezaDelCiclo)
                {
                    Fallar("Se perdió la sujeción durante la elevación.");
                    return;
                }
                if (!elevacion.EnAlturaSegura)
                {
                    tiempoArriba = 0f;
                    break;
                }
                elevacion.PausarMovimiento();
                tiempoArriba += Time.fixedDeltaTime;
                if (tiempoArriba >= segundosConfirmacionArriba)
                {
                    CambiarEstado(EstadoGrua.PiezaElevada);
                    Debug.Log("Grúa: pieza del ciclo sujeta y elevada. Lista para traslado: " +
                        piezaDelCiclo.name + " | Categoría: " + categoria + " | Destino: " + almacenAsignado, this);
                }
                break;

            case EstadoGrua.PiezaElevada:
                if (!PiezaListaParaTraslado || !elevacion.EnRecogidaHorizontal)
                {
                    Fallar("La grúa perdió la pieza o su posición antes del traslado al almacén.");
                    return;
                }
                IniciarTraslado();
                break;
        }
    }

    // Identifica el destino incluso si se perdió la referencia al componente en la escena.
    private string EtiquetaDestino => almacenAsignado == ConfiguracionClasificacion.Almacen.Almacen1
        ? EtiquetasEstacion.Almacen1 : almacenAsignado == ConfiguracionClasificacion.Almacen.Almacen2
        ? EtiquetasEstacion.Almacen2 : "Almacén sin asignar";

    /// <summary>
    /// Selecciona el haz, la superficie de apoyo y el destino horizontal del almacén asignado.
    /// </summary>
    private void IniciarTraslado()
    {
        if (almacenAsignado == ConfiguracionClasificacion.Almacen.Almacen1)
        {
            almacenDestino = sensorAlmacen1;
            apoyoDestino = apoyoAlmacen1;
            destinoGrua = ElevacionGarra.DestinoHorizontal.Almacen1;
        }
        else if (almacenAsignado == ConfiguracionClasificacion.Almacen.Almacen2)
        {
            almacenDestino = sensorAlmacen2;
            apoyoDestino = apoyoAlmacen2;
            destinoGrua = ElevacionGarra.DestinoHorizontal.Almacen2;
        }
        else
        {
            Fallar("No hay un almacén asignado a la pieza del ciclo.");
            return;
        }
        almacenDestino.Leer();
        if (!almacenDestino.LecturaValida || almacenDestino.HazInterrumpido)
        {
            Fallar(EtiquetaDestino + " | El haz del almacén de destino debe estar válido y libre antes del traslado.");
            return;
        }
        if (!elevacion.TrasladarAlAlmacen(destinoGrua, piezaDelCiclo))
        {
            Fallar(elevacion.ErrorMovimiento);
            return;
        }
        CambiarEstado(EstadoGrua.TrasladandoAlmacen);
    }

    /// <summary>
    /// Coordina descenso, liberación, apoyo estable, incremento del contador y retorno del pórtico.
    /// </summary>
    private void ActualizarDeposito()
    {
        if (almacenDestino == null || !almacenDestino.isActiveAndEnabled || !almacenDestino.Configurado ||
            apoyoDestino == null || !apoyoDestino.isActiveAndEnabled || !apoyoDestino.Configurado)
        {
            Fallar(EtiquetaDestino + " | Se perdió el sensor o el apoyo del almacén seleccionado.");
            return;
        }
        if (estado <= EstadoGrua.DescensoFinal && elevacion.PiezaActual != piezaDelCiclo)
        {
            Fallar("Se perdió la pieza durante el traslado o el descenso al almacén.");
            return;
        }
        if (estado != EstadoGrua.TrasladandoAlmacen && estado != EstadoGrua.VolviendoReposo &&
            !elevacion.EnPosicionHorizontal(destinoGrua))
        {
            Fallar("La grúa abandonó la posición horizontal del almacén durante el depósito.");
            return;
        }
        if (estado >= EstadoGrua.EsperandoApertura && !elevacion.LiberacionCompletada)
        {
            Fallar("La pieza debe permanecer liberada durante la confirmación y el retorno.");
            return;
        }

        switch (estado)
        {
            case EstadoGrua.TrasladandoAlmacen:
                if (!elevacion.EnAlturaSegura)
                {
                    Fallar("El traslado horizontal perdió la altura segura.");
                    return;
                }
                if (!elevacion.EnPosicionHorizontal(destinoGrua))
                    break;
                elevacion.PausarMovimiento();
                almacenDestino.Leer();
                if (!almacenDestino.LecturaValida || almacenDestino.HazInterrumpido)
                {
                    Fallar(EtiquetaDestino + " | El haz del almacén está ocupado antes de comenzar el descenso.");
                    return;
                }
                if (!elevacion.DescenderParaDepositar(elevacion.zLimiteDeposito, piezaDelCiclo))
                {
                    Fallar(elevacion.ErrorMovimiento);
                    return;
                }
                CambiarEstado(EstadoGrua.BajandoAlmacen);
                break;

            case EstadoGrua.BajandoAlmacen:
                almacenDestino.Leer();
                if (!almacenDestino.LecturaValida ||
                    (almacenDestino.HazInterrumpido && almacenDestino.PiezaDetectada != piezaDelCiclo))
                {
                    Fallar(EtiquetaDestino + " | El haz del almacén no es válido o detectó un objeto distinto de la pieza transportada.");
                    return;
                }
                if (almacenDestino.PiezaDetectada == piezaDelCiclo)
                {
                    deteccionEnAlmacen = true;
                    elevacion.PausarMovimiento();
                    float zSoltar = Mathf.Max(elevacion.zLimiteDeposito,
                        elevacion.garraVer.localPosition.z - descensoExtra);
                    if (PiezaApoyadaEnAlmacen)
                    {
                        SoltarEnAlmacen();
                        break;
                    }
                    if (!elevacion.DescenderParaDepositar(zSoltar, piezaDelCiclo))
                    {
                        Fallar(elevacion.ErrorMovimiento);
                        return;
                    }
                    CambiarEstado(EstadoGrua.DescensoFinal);
                }
                else if (elevacion.EnAlturaDeposito || PiezaApoyadaEnAlmacen)
                    Fallar(EtiquetaDestino + " | Se alcanzó el límite de descenso o el apoyo sin detectar la pieza en el haz. Revisá la posición del sensor del almacén.");
                break;

            case EstadoGrua.DescensoFinal:
                if (elevacion.EnAlturaDeposito || PiezaApoyadaEnAlmacen)
                    SoltarEnAlmacen();
                break;

            case EstadoGrua.Liberando:
                if (elevacion.LiberacionCompletada)
                    CambiarEstado(EstadoGrua.EsperandoApertura);
                break;

            case EstadoGrua.EsperandoApertura:
                if (!cierre.isActiveAndEnabled)
                {
                    Fallar("El cierre debe estar activo para abrir después de soltar la pieza.");
                    return;
                }
                if (cierre.Abierta)
                {
                    tiempoDepositoEstable = 0f;
                    CambiarEstado(EstadoGrua.ConfirmandoDeposito);
                }
                break;

            case EstadoGrua.ConfirmandoDeposito:
                if (!cierre.Abierta || piezaDelCiclo.isKinematic || !PiezaApoyadaEnAlmacen ||
                    piezaDelCiclo.velocity.sqrMagnitude > velocidadMaximaDeposito * velocidadMaximaDeposito ||
                    piezaDelCiclo.angularVelocity.sqrMagnitude > giroMaximoDeposito * giroMaximoDeposito)
                {
                    tiempoDepositoEstable = 0f;
                    break;
                }
                tiempoDepositoEstable += Time.fixedDeltaTime;
                if (tiempoDepositoEstable < segundosConfirmacionDeposito)
                    break;
                if (!deteccionEnAlmacen || depositoRegistrado || !almacenDestino.RegistrarDeposito(piezaDelCiclo))
                {
                    Fallar("No se pudo registrar una única entrega de la pieza en el almacén seleccionado.");
                    return;
                }
                depositoRegistrado = true;
                if (!elevacion.RetraerVacia())
                {
                    Fallar(elevacion.ErrorMovimiento);
                    return;
                }
                CambiarEstado(EstadoGrua.RetraiendoVacia);
                break;

            case EstadoGrua.RetraiendoVacia:
                if (!elevacion.EnAlturaSegura)
                    break;
                if (!elevacion.VolverAlReposoVacia())
                {
                    Fallar(elevacion.ErrorMovimiento);
                    return;
                }
                CambiarEstado(EstadoGrua.VolviendoReposo);
                break;

            case EstadoGrua.VolviendoReposo:
                if (!elevacion.EnAlturaSegura || !cierre.Abierta)
                {
                    Fallar("El retorno requiere la garra abierta y en altura segura.");
                    return;
                }
                if (!elevacion.EnReposo)
                    break;
                elevacion.PausarMovimiento();
                cierre.enabled = true;
                cierre.Abrir();
                cierre.piezaObjetivo = null;
                string nombreDepositado = piezaDelCiclo.name;
                GameObject objetoDepositado = piezaDelCiclo.gameObject;
                apoyoDestino.LiberarPiezaRetirada(piezaDelCiclo);
                objetoDepositado.SetActive(false);
                sensorAlmacen1.LiberarPiezaRetirada(piezaDelCiclo);
                sensorAlmacen2.LiberarPiezaRetirada(piezaDelCiclo);
                Destroy(objetoDepositado);
                CambiarEstado(EstadoGrua.Finalizado);
                Debug.Log("Ciclo terminado: " + nombreDepositado + " depositada en " + almacenAsignado +
                    ". Grúa en reposo. Total del almacén: " + almacenDestino.PiezasDepositadas, this);
                break;
        }
    }

    private void SoltarEnAlmacen()
    {
        if (!deteccionEnAlmacen || elevacion.PiezaActual != piezaDelCiclo ||
            !elevacion.EnPosicionHorizontal(destinoGrua))
        {
            Fallar("La entrega requiere la pieza del ciclo sujeta y detectada en el almacén seleccionado.");
            return;
        }
        elevacion.PausarMovimiento();
        elevacion.SoltarPieza();
        CambiarEstado(EstadoGrua.Liberando);
    }

    /// <summary>
    /// Conserva el resultado mientras coincidan las identidades de la pieza inspeccionada y la
    /// transportada.
    /// </summary>
    private bool ActualizarClasificacion()
    {
        if (mediciones == null || !mediciones.isActiveAndEnabled)
        {
            Fallar("Falta MedicionesMesa o se desactivó durante la clasificación.");
            return false;
        }
        if (!string.IsNullOrEmpty(mediciones.Alerta))
        {
            Fallar("La mesa tiene una alerta: " + mediciones.Alerta);
            return false;
        }
        if (piezaClasificada != null)
        {
            if (mediciones.PiezaDelCiclo != piezaClasificada ||
                inspeccion.PiezaDelCiclo != piezaClasificada || !mediciones.InspeccionCompletada)
            {
                Fallar("Las mediciones ya no corresponden a la pieza clasificada.");
                return false;
            }
            return true;
        }
        if (!mediciones.InspeccionCompletada)
            return true;
        if (mediciones.PiezaDelCiclo == null || mediciones.PiezaDelCiclo != inspeccion.PiezaDelCiclo ||
            !mediciones.AlturaLeida)
        {
            Fallar("Las mediciones completas no pertenecen a la pieza del ciclo.");
            return false;
        }
        categoria = configuracionDelCiclo.Clasificar(
            mediciones.MaterialMedido, mediciones.AlturaUnidadesUnity, mediciones.ColorMedido);
        almacenAsignado = configuracionDelCiclo.AlmacenPara(categoria);
        if (almacenAsignado == ConfiguracionClasificacion.Almacen.SinAsignar)
        {
            Fallar("La pieza no coincide con una categoría del criterio elegido. " +
                "Revisá S1 (material), S2 (altura y tolerancia) o S3 (color) según el criterio elegido. " +
                "Altura medida: " + mediciones.AlturaUnidadesUnity + " unidades Unity.");
            return false;
        }
        piezaClasificada = mediciones.PiezaDelCiclo;
        Debug.Log("Clasificación por " + configuracionDelCiclo.CriterioActual + " | " + piezaClasificada.name + " | Categoría: " + categoria +
            " | Destino: " + almacenAsignado, this);
        return true;
    }

    private void CambiarEstado(EstadoGrua nuevoEstado)
    {
        estado = nuevoEstado;
        limitePaso = Time.fixedTime + segundosMaximosPorPaso;
        Debug.Log("Grúa: " + nuevoEstado, this);
    }

    /// <summary>
    /// Conserva la etapa y propaga el motivo de la parada para que el operador pueda localizarla.
    /// </summary>
    private void Fallar(string motivo)
    {
        etapaDetenida = estado.ToString();
        estado = EstadoGrua.Alerta;
        alerta = motivo;
        if (elevacion != null)
            elevacion.PausarMovimiento();
        if (inspeccion != null)
            inspeccion.NotificarFalloGrua(motivo);
        Debug.LogError("Grúa detenida. " + EtiquetasEstacion.Mostrar(motivo), this);
    }

    private void OnDisable()
    {
        if (preparado && control != null && control.SistemaIniciado && elevacion != null)
            elevacion.PausarMovimiento();
    }
}
