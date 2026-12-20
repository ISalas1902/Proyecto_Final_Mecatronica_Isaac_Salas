using UnityEditor;
using UnityEngine;

// El operador ve órdenes y resultados. Las referencias y los ajustes conservan sus nombres serializados.
/// <summary>
/// Comparte la edición serializada, los mandos manuales y la presentación de estados. Las subclases
/// eligen qué campos mostrar.
/// </summary>
public abstract class InspectorEstacion : Editor
{
    private bool montaje;
    private double proximaActualizacion;
    /// <summary>
    /// Limita el refresco del inspector en Play para mostrar los estados sin repintar
    /// continuamente.
    /// </summary>
    public override bool RequiresConstantRepaint()
    {
        if (!Application.isPlaying || EditorApplication.timeSinceStartup < proximaActualizacion) return false;
        proximaActualizacion = EditorApplication.timeSinceStartup + 0.12;
        return true;
    }

    /// <summary>
    /// Lee la versión serializada, dibuja el inspector específico y conserva los cambios de sus
    /// propiedades.
    /// </summary>
    public sealed override void OnInspectorGUI()
    {
        serializedObject.Update();
        Dibujar();
        serializedObject.ApplyModifiedProperties();
    }

    protected abstract void Dibujar();

    /// <summary>
    /// Expone las referencias y ajustes por nombre de campo y bloquea su edición en Play.
    /// </summary>
    protected bool Montaje(params string[] campos)
    {
        montaje = EditorGUILayout.Foldout(montaje, "Montaje y ajustes", true);
        if (!montaje) return false;
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            foreach (string campo in campos)
            {
                if (string.IsNullOrEmpty(campo)) continue;
                var p = serializedObject.FindProperty(campo);
                if (p == null) continue;
                string etiqueta = EtiquetaDeMontaje(campo);
                if (etiqueta == null) EditorGUILayout.PropertyField(p, true);
                else EditorGUILayout.PropertyField(p, new GUIContent(etiqueta), true);
            }
        }
        return true;
    }

    // La etiqueta puede cambiar sin romper los enlaces guardados por nombre de campo.
    private static string EtiquetaDeMontaje(string campo)
    {
        switch (campo)
        {
            case "sensor2": return "S1 · Inductivo";
            case "sensor6": return "S5 · Capacitivo";
            case "anguloSensor2": return "Ángulo S1 · Material";
            case "anguloSensor3": return "Ángulo S2 · Altura";
            case "anguloSensor4": return "Ángulo S3 · Color";
            case "anguloSensor5": return "Ángulo S4 · Brillo";
            default: return null;
        }
    }

    /// <summary>
    /// Presenta un mando manual y comprueba si el estado del componente permite editarlo.
    /// </summary>
    protected void Orden(string nombre, string etiqueta)
    {
        var p = serializedObject.FindProperty(nombre);
        var componente = target as Behaviour;
        using (new EditorGUI.DisabledScope(!Application.isPlaying || ControlSecuencia.EnAutomatico ||
            (componente != null && !componente.isActiveAndEnabled) || (!LectorModbusM100.Disponible && !p.boolValue)))
            p.boolValue = EditorGUILayout.Toggle(etiqueta, p.boolValue);
    }

    /// <summary>
    /// Muestra la consigna firmada y el mando de prueba del eje.
    /// </summary>
    protected void Pulsos(string motor, string orden, string etiqueta)
    {
        var valor = serializedObject.FindProperty(motor).FindPropertyRelative("pulsos");
        using (new EditorGUI.DisabledScope(ControlSecuencia.EnAutomatico || serializedObject.FindProperty(orden).boolValue))
            valor.intValue = EditorGUILayout.IntField("Pulsos con signo", valor.intValue);
        if (valor.intValue == 0 || valor.intValue < -32767 || valor.intValue > 32767)
            EditorGUILayout.HelpBox("Introduce de 1 a 32767 pulsos, con el signo del sentido.", MessageType.Warning);
        Orden(orden, etiqueta);
    }

    protected static void Lectura(string nombre, string valor) => EditorGUILayout.LabelField(nombre, valor);
    protected static void Entrada(int bit, string nombre)
    {
        var plc = LectorModbusM100.Actual;
        if (plc == null || !plc.UsarPlc) return;
        string valor = plc.IntentarLeerBit(bit, out bool activo) ? (activo ? "Activa" : "Libre") : "Sin lectura";
        Lectura(nombre + " (%M" + bit + ")", valor);
    }

    protected static void Aviso(string texto)
    {
        if (!string.IsNullOrEmpty(texto)) EditorGUILayout.HelpBox(EtiquetasEstacion.Mostrar(texto), MessageType.Warning);
    }
}

/// <summary>
/// Presenta los mandos de operación, la calibración y las referencias del montaje en inspectores
/// personalizados.
/// </summary>
/// <remarks>
/// Mantener este archivo bajo Editor. Seleccionar el objeto de ControlSecuencia para preparar la
/// clasificación y consultar la etapa. Los campos se resuelven por su nombre serializado. Si se
/// cambia un campo en el componente, actualizar también las búsquedas del inspector y comprobar la
/// escena guardada.
/// </remarks>
[CustomEditor(typeof(ControlSecuencia))]
public class ControlSecuenciaEditor : InspectorEstacion
{
    private bool preparacion;
    protected override void Dibujar()
    {
        var control = (ControlSecuencia)target;
        var grua = control.GetComponent<SecuenciaGrua>();
        var mesa = control.Mesa;
        var inspeccion = mesa != null ? mesa.GetComponent<SecuenciaInspeccion>() : null;
        var medidas = mesa != null ? mesa.GetComponent<MedicionesMesa>() : null;
        bool iniciado = control.SistemaIniciado;
        var continuo = serializedObject.FindProperty("cicloContinuo");
        using (new EditorGUI.DisabledScope(iniciado))
            continuo.boolValue = EditorGUILayout.Toggle("Ciclo continuo", continuo.boolValue);

        string alerta = control.Alerta;
        if (string.IsNullOrEmpty(alerta) && inspeccion != null) alerta = inspeccion.Alerta;
        if (string.IsNullOrEmpty(alerta) && medidas != null) alerta = medidas.Alerta;
        if (string.IsNullOrEmpty(alerta) && grua != null) alerta = grua.AlertaOperador;
        if (!iniciado)
        {
            if (string.IsNullOrEmpty(alerta)) alerta = control.AvisoInicio;
            bool lista = Application.isPlaying && control.isActiveAndEnabled && LectorModbusM100.Disponible &&
                grua != null && grua.PreparadaParaIniciar && string.IsNullOrEmpty(grua.ErrorConfiguracion);
            using (new EditorGUI.DisabledScope(!lista))
                if (GUILayout.Button("Iniciar secuencia", GUILayout.Height(28)))
                {
                    serializedObject.ApplyModifiedProperties();
                    grua.IniciarSistemaConfigurado();
                }
            if (grua == null) Aviso("Asigna SecuenciaGrua en este mismo objeto.");
            else if (!string.IsNullOrEmpty(grua.ErrorConfiguracion)) Aviso(grua.ErrorConfiguracion);
            else if (!string.IsNullOrEmpty(grua.ValidarAlmacenes())) Aviso(grua.ValidarAlmacenes());
            if (Application.isPlaying && !LectorModbusM100.Disponible) Aviso(LectorModbusM100.Actual.Estado);
        }
        else if (control.CicloContinuoActivo && string.IsNullOrEmpty(alerta))
        {
            if (GUILayout.Button(control.PausaSolicitada ? "Reanudar" : "Pausar al terminar el ciclo"))
                control.SolicitarPausa(!control.PausaSolicitada);
            if (control.PausaSolicitada && !control.EnPausa) Lectura("Pausa", "Al terminar este ciclo");
        }

        if (control.PuedeVolverAManual && GUILayout.Button("Pasar a manual"))
            control.VolverAManual();
        string etapa = control.Etapa;
        string rotulo = EtiquetasEstacion.Etapa(etapa);
        Lectura("Etapa", rotulo == etapa ? ObjectNames.NicifyVariableName(etapa) : rotulo);
        Lectura("S2 · Altura de la pieza", medidas != null ? medidas.MedidaVisible : "Sin medida");
        if (medidas != null && medidas.MaterialMedido != MedicionesMesa.MaterialPieza.SinLectura)
            Lectura("S1 · Material", medidas.MaterialMedido == MedicionesMesa.MaterialPieza.Metalica ? "Metálica" : "Plástica");
        if (grua != null)
        {
            Lectura("Almacén 1 / Almacén 2", grua.Total1 + " / " + grua.Total2);
            if (grua.AlmacenAsignado != ConfiguracionClasificacion.Almacen.SinAsignar)
                Lectura("Destino", grua.AlmacenAsignado == ConfiguracionClasificacion.Almacen.Almacen1 ? "Almacén 1" : "Almacén 2");
        }
        if (iniciado) Lectura("Ciclos completados", control.CiclosCompletados.ToString());
        Aviso(alerta);
        preparacion = EditorGUILayout.Foldout(preparacion, "Preparar clasificación y calibración", true);
        if (preparacion && grua != null) DibujarRegla(grua, iniciado);
        if (Montaje("sensorEntrada", "sensorInductivo", "banda", "piston", "segundosHazLibre", "mesa",
            "portapiezas", "posicionCargaPortapiezas", "posicionCargaPieza", "prefabsPiezas", "segundosMaximosTrasladoPortapiezas"))
            Ubicaciones(mesa, inspeccion, medidas, grua);
    }

    private static void Ubicaciones(ControlPlataforma mesa, SecuenciaInspeccion inspeccion, MedicionesMesa medidas, SecuenciaGrua grua)
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Ir al objeto asignado", EditorStyles.boldLabel);
        Ubicacion(inspeccion, "baseBrazo", "Base del brazo");
        Ubicacion(inspeccion, "posturasBrazo", "Posturas del brazo");
        Ubicacion(inspeccion, "boquilla", "Boquilla de succión");
        Ubicacion(inspeccion, "bandaPiezas", "Cinta de piezas");
        Ubicacion(inspeccion, "sensorBandaPiezas", "Haz de la cinta de piezas");
        Ubicacion(mesa, "sensorPin", "Referencia de la mesa");
        Ubicacion(mesa, "sensor2", "S1 · Inductivo");
        Ubicacion(inspeccion, "desplazadorAltura", "Desplazador de altura");
        Ubicacion(medidas, "altura", "S2 · Altura");
        Ubicacion(medidas, "color", "S3 · Color");
        Ubicacion(medidas, "brillo", "S4 · Claro / oscuro");
        Ubicacion(mesa, "sensor6", "S5 · Capacitivo");
        Ubicacion(grua, "elevacion", "Ejes del pórtico");
        Ubicacion(grua, "sensorAlmacen1", "Haz del almacén 1");
        Ubicacion(grua, "sensorAlmacen2", "Haz del almacén 2");
    }

    private static void Ubicacion(Object origen, string campo, string nombre)
    {
        Component c = origen != null ? new SerializedObject(origen).FindProperty(campo).objectReferenceValue as Component : null;
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.PrefixLabel(nombre);
            if (c == null) { EditorGUILayout.LabelField("Sin asignar"); return; }
            if (GUILayout.Button(c.gameObject.name))
            {
                Selection.activeGameObject = c.gameObject;
                EditorGUIUtility.PingObject(c.gameObject);
            }
        }
    }

    /// <summary>
    /// Edita la distribución de almacenes y los patrones de altura antes de iniciar el ciclo.
    /// </summary>
    private static void DibujarRegla(SecuenciaGrua grua, bool iniciada)
    {
        var datos = new SerializedObject(grua);
        datos.Update();
        var regla = datos.FindProperty("configuracionAlmacenes");
        using (new EditorGUI.DisabledScope(iniciada))
        {
            var criterio = regla.FindPropertyRelative("criterio");
            EditorGUILayout.PropertyField(criterio, new GUIContent("Clasificar por"));
            var tipo = (ConfiguracionClasificacion.Criterio)criterio.enumValueIndex;
            if (tipo == ConfiguracionClasificacion.Criterio.Color)
            {
                var color = regla.FindPropertyRelative("colorAlmacen1");
                color.enumValueIndex = 1 + EditorGUILayout.Popup("Almacén 1 recibe",
                    color.enumValueIndex == (int)SensorColor.ColorPieza.Negro ? 1 : 0, new[] { "Blanco", "Negro" });
            }
            else
            {
                bool material = tipo == ConfiguracionClasificacion.Criterio.Material;
                var grupo = regla.FindPropertyRelative(material ? "materialAlmacen1" : "alturaAlmacen1");
                grupo.enumValueIndex = EditorGUILayout.Popup("Almacén 1 recibe", grupo.enumValueIndex,
                    material ? new[] { "Metálicas", "Plásticas" } : new[] { "15 mm", "18 mm" });
            }
            EditorGUILayout.PropertyField(regla.FindPropertyRelative("lectura15mm"), new GUIContent("Patrón 15 mm (unidades Unity)"));
            EditorGUILayout.PropertyField(regla.FindPropertyRelative("lectura18mm"), new GUIContent("Patrón 18 mm (unidades Unity)"));
            if (tipo == ConfiguracionClasificacion.Criterio.Altura)
                EditorGUILayout.PropertyField(regla.FindPropertyRelative("toleranciaAltura"), new GUIContent("Tolerancia (unidades Unity)"));
        }
        datos.ApplyModifiedProperties();
        EditorGUILayout.LabelField(grua.DistribucionAlmacenes, EditorStyles.wordWrappedLabel);
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de LectorModbusM100 dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(LectorModbusM100))]
public class InspectorConexion : InspectorEstacion
{
    protected override void Dibujar()
    {
        var plc = (LectorModbusM100)target;
        var usar = serializedObject.FindProperty("usarPlc");
        using (new EditorGUI.DisabledScope(Application.isPlaying))
            usar.boolValue = EditorGUILayout.Toggle("Usar PLC", usar.boolValue);
        EditorGUILayout.LabelField("Estado", Application.isPlaying ? EtiquetasEstacion.Mostrar(plc.Estado) :
            (usar.boolValue ? "PLC al entrar en Play" : "Solo gemelo"), EditorStyles.wordWrappedLabel);
        if (Application.isPlaying && !string.IsNullOrEmpty(plc.UltimaOrden))
            EditorGUILayout.LabelField("Última orden", plc.UltimaOrden, EditorStyles.wordWrappedLabel);
        if (Montaje("ip", "puerto", "unitId", "intervaloMs", "cilindroM204"))
        {
            EditorGUILayout.LabelField("Marcas de los motores", EditorStyles.boldLabel);
            MarcasMotor("marcasPorticoV", "Pórtico vertical · %MW40", "%Q0.2.52 / %Q0.2.53 / %Q0.2.54");
            MarcasMotor("marcasPorticoH", "Pórtico horizontal · %MW30", "%Q0.2.55 / %Q0.2.56 / %Q0.2.57");
            MarcasMotor("marcasCinta", "Cinta de piezas · %MW20", "%Q0.2.58 / %Q0.2.59 / %Q0.2.60");
            MarcasMotor("marcasMesa", "Mesa · %MW10", "%Q0.2.61 / %Q0.2.62 / %Q0.2.63");
        }
    }

    private void MarcasMotor(string campo, string nombre, string salidas)
    {
        var par = serializedObject.FindProperty(campo);
        par.isExpanded = EditorGUILayout.Foldout(par.isExpanded, nombre, true);
        if (!par.isExpanded) return;
        EditorGUI.indentLevel++;
        EditorGUILayout.LabelField("PUL / DIR / EN (TFG)", salidas, EditorStyles.wordWrappedLabel);
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            EditorGUILayout.PropertyField(par.FindPropertyRelative("marcha"),
                new GUIContent("Marcha (%M)", "Marca que habilita el TON de este eje en el programa ST cargado."));
            EditorGUILayout.PropertyField(par.FindPropertyRelative("fin"),
                new GUIContent("Fin (%M)", "Marca que recibe Q del CTU. El PLC la actualiza."));
        }
        EditorGUI.indentLevel--;
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlBandas dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlBandas))]
public class InspectorBanda : InspectorEstacion
{
    protected override void Dibujar()
    {
        var banda = (ControlBandas)target;
        if (banda.EsCintaPiezas) Pulsos("motor", "encendido", "Activar cinta");
        else
        {
            using (new EditorGUI.DisabledScope(banda.encendido))
                Orden("enRetroceso", "Retroceso");
            Orden("encendido", "Encender banda");
        }
        Montaje("cintaDePiezas", "velocidad");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlPlataforma dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlPlataforma))]
public class InspectorPlataforma : InspectorEstacion
{
    protected override void Dibujar()
    {
        Pulsos("motor", "probarGiro", "Girar mesa");
        Entrada(107, "Opacidad · planta");
        Montaje("sensorPin", "sensor2", "sensor6", "pulsador", "velocidadGrados", "anguloSensor2",
            "anguloSensor3", "anguloSensor4", "anguloSensor5", "zApagado", "zEncendido");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ElevacionGarra dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ElevacionGarra))]
public class InspectorPortico : InspectorEstacion
{
    protected override void Dibujar()
    {
        EditorGUILayout.LabelField("Horizontal", EditorStyles.boldLabel);
        Pulsos("horizontal", "probarHorizontal", "Mover horizontal");
        EditorGUILayout.LabelField("Vertical", EditorStyles.boldLabel);
        Pulsos("vertical", "probarVertical", "Mover vertical");
        var grua = (ElevacionGarra)target;
        Aviso(grua.ErrorMovimiento);
        if (!ControlSecuencia.EnAutomatico) Aviso(grua.AvisoPrueba);
        Montaje("controlCierre", "garra", "garraVer", "velocidadHorizontal", "velocidad",
            "yReposo", "yRecoger", "yAlmacen1", "yAlmacen2", "zRetraido", "zRecoger", "zLimiteDeposito");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlCierreGarra dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlCierreGarra))]
public class InspectorPinza : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("cerrar", "Cerrar garra");
        Entrada(101, "Garra cerrada · planta");
        Entrada(102, "Garra abierta · planta");
        Montaje("grip01", "grip02", "grip03", "grip04", "piezaObjetivo", "velocidad", "tiempoMaximoCierre");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlSuccion dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlSuccion))]
public class InspectorVentosa : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("vacioActivo", "Activar succión");
        Orden("extender", "Extender boquilla");
        Montaje("puntoContacto", "capasPiezas", "toleranciaContacto", "posicionRetraida", "posicionExtendida", "velocidad");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de MovimientoDesplazador dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(MovimientoDesplazador))]
public class InspectorDesplazador : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("extender", "Extender desplazador");
        Entrada(105, "Retraído · planta");
        Entrada(106, "Extendido · planta");
        Montaje("velocidad", "posicionRetraida", "posicionExtendida");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlPiston dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlPiston))]
public class InspectorPiston : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("subir", "Subir pistón");
        Montaje("posicionAbajo", "posicionArriba", "velocidad");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlBaseSuccion dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlBaseSuccion))]
public class InspectorBase : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("irAPosicion2", "Ir a segunda posición");
        Entrada(111, "Base en posición uno · planta");
        Entrada(112, "Base en posición cero · planta");
        Montaje("duracionRecorrido", "posicion1", "posicion2", "rotacion1", "rotacion2");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlPosturasBrazo dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlPosturasBrazo))]
public class InspectorBrazo : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("irAPosicion2", "Ir a segunda postura");
        Entrada(109, "Brazo en posición cero · planta");
        Entrada(110, "Brazo en posición uno · planta");
        Montaje("motorRot", "soporteCor", "placaUnion", "duracionRecorrido", "motorRot1",
            "motorRot2", "soporteCorRot1", "soporteCorRot2", "placaPos1", "placaPos2", "placaRot1", "placaRot2");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SensorAltura dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SensorAltura))]
public class InspectorAltura : InspectorEstacion
{
    protected override void Dibujar()
    {
        var altura = (SensorAltura)target;
        Lectura("S2 · Altura de la pieza", altura.MedidaVisible);
        Orden("medir", "Medir");
        if (altura.MedicionValida && !altura.PiezaValida) Aviso("Pieza fuera de los límites de altura.");
        Montaje("origenMedicion", "referenciaSuperficie", "desplazador", "capasPiezas", "alcanceMaximo", "alturaMinima", "alturaMaxima");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de HazEstacion dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(HazEstacion), true)]
public class InspectorHaz : InspectorEstacion
{
    protected override void Dibujar()
    {
        var haz = (HazEstacion)target;
        Lectura("Haz (local o PLC)", haz.InterrumpidoVisible ? "Interrumpido" : "Libre");
        if (haz is SensorAlmacen almacen) Lectura("Piezas depositadas", almacen.PiezasDepositadas.ToString());
        Montaje("salidaHaz", "llegadaHaz", "capasDetectables", "capasPiezas", "capaPin",
            haz is SensorFotoelectrico ? null : "activoEnCero", "grosorHaz", "materialHaz",
            haz is SensorAlmacen ? "bitPlc" : null);
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SensorInductivo dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SensorInductivo))]
public class InspectorInductivo : InspectorEstacion
{
    protected override void Dibujar()
    {
        Lectura(EtiquetasEstacion.Canal(serializedObject.FindProperty("entradaPlc").intValue), ((SensorInductivo)target).DetectandoMetal ? "Sí" : "No");
        Montaje("entradaPlc");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SensorCapacitivo dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SensorCapacitivo))]
public class InspectorCapacitivo : InspectorEstacion
{
    protected override void Dibujar()
    {
        Lectura("S5 · Presencia", ((SensorCapacitivo)target).PiezaDetectada ? "Sí" : "No");
        Montaje("capasDetectables");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SensorColor dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SensorColor))]
public class InspectorColor : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("medir", "Medir");
        Lectura("S3 · Color", ((SensorColor)target).ColorDetectado.ToString());
        if (((SensorColor)target).VinculadoAOpacidad) Entrada(107, "Fotocélula de opacidad · planta");
        Montaje("capasPiezas", "maximoNegro", "minimoBlanco", "dispararConOpacidad");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SensorClaroOscuro dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SensorClaroOscuro))]
public class InspectorClaroOscuro : InspectorEstacion
{
    protected override void Dibujar()
    {
        Orden("medir", "Medir");
        Lectura("S4 · Claro / oscuro", ((SensorClaroOscuro)target).ResultadoDetectado.ToString());
        if (((SensorClaroOscuro)target).VinculadoAOpacidad) Entrada(107, "Fotocélula de opacidad · planta");
        Montaje("capasPiezas", "umbralClaro", "dispararConOpacidad");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SecuenciaGrua dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SecuenciaGrua))]
public class InspectorSecuenciaGrua : InspectorEstacion
{
    protected override void Dibujar()
    {
        Montaje("inspeccion", "elevacion", "sensorAlmacen1", "sensorAlmacen2", "apoyoAlmacen1", "apoyoAlmacen2",
            "descensoExtra", "segundosConfirmacionDeposito", "velocidadMaximaDeposito", "giroMaximoDeposito",
            "segundosMaximosPorPaso", "segundosConfirmacionArriba");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de SecuenciaInspeccion dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(SecuenciaInspeccion))]
public class InspectorInspeccion : InspectorEstacion
{
    protected override void Dibujar()
    {
        Montaje("desplazadorAltura", "bandaPortapiezas", "inductivoTope", "baseBrazo", "posturasBrazo",
            "boquilla", "bandaPiezas", "arrastrePiezas", "sensorBandaPiezas", "apoyoBandaPiezas",
            "segundosMaximosPorPaso", "segundosMaximosInspeccion", "segundosMaximosTransporte", "segundosParadaEstable", "avanceTrasHaz",
            "velocidadMaximaParada", "giroMaximoParada");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de MedicionesMesa dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(MedicionesMesa))]
public class InspectorMediciones : InspectorEstacion
{
    protected override void Dibujar()
    {
        var m = (MedicionesMesa)target;
        Lectura("S2 · Altura de la pieza", m.MedidaVisible);
        Aviso(m.Alerta);
        Montaje("altura", "color", "brillo", "segundosMaximosDesplazador");
    }
}



/// <summary>
/// Presenta los mandos y las lecturas de ArrastreBanda dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ArrastreBanda))]
public class InspectorArrastre : InspectorEstacion
{
    protected override void Dibujar() => Montaje("controlBandas", "direccionMundo", "velocidad");
}

/// <summary>
/// Presenta los mandos y las lecturas de ControlRotor dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ControlRotor))]
public class InspectorRotor : InspectorEstacion
{
    protected override void Dibujar()
    {
        var rotor = (ControlRotor)target;
        if (rotor.bandaAsociada == null) Orden("encendido", "Girar rotor");
        else Lectura("Sigue a la banda", rotor.bandaAsociada.name);
        Montaje("bandaAsociada", "velocidad");
    }
}

/// <summary>
/// Presenta los mandos y las lecturas de ApoyoPieza dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ApoyoPieza), true)]
public class InspectorApoyo : InspectorEstacion
{
    protected override void Dibujar() => Montaje("superficie");
}

/// <summary>
/// Presenta los mandos y las lecturas de ContactoGrip dentro del Inspector de Unity.
/// </summary>
[CustomEditor(typeof(ContactoGrip))]
public class InspectorGrip : InspectorEstacion
{
    protected override void Dibujar()
    {
        Lectura("Contacto con pieza", ((ContactoGrip)target).EnContacto ? "Sí" : "No");
        Montaje("capasPiezas");
    }
}

/// <summary>
/// Crea una variante roja para las pruebas a partir de un prefab del proyecto con Rigidbody.
/// </summary>
public static class CrearPiezaRoja
{
    [MenuItem("Assets/TFG/Crear pieza roja de 18 mm", true)]
    private static bool SeleccionValida()
    {
        var prefab = Selection.activeObject as GameObject;
        return !Application.isPlaying && prefab != null && AssetDatabase.Contains(prefab) &&
            PrefabUtility.IsPartOfPrefabAsset(prefab) && prefab.GetComponent<Rigidbody>() != null;
    }

    /// <summary>
    /// Genera una variante roja a partir del prefab seleccionado y conserva el recurso original.
    /// </summary>
    [MenuItem("Assets/TFG/Crear pieza roja de 18 mm")]
    private static void Crear()
    {
        var original = (GameObject)Selection.activeObject;
        var visual = original.GetComponentInChildren<Renderer>();
        var blanco = visual != null ? visual.sharedMaterial : null;
        if (blanco == null || (!blanco.HasProperty("_BaseColor") && !blanco.HasProperty("_Color")))
        {
            Debug.LogError("El primer Renderer de la pieza necesita un material con color base.", original);
            return;
        }

        string carpeta = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(original)).Replace('\\', '/');
        string ruta = AssetDatabase.GenerateUniqueAssetPath(carpeta + "/PiezaRoja18.prefab");
        string rutaMaterial = AssetDatabase.GenerateUniqueAssetPath(carpeta + "/RojoInspeccion.mat");
        var rojo = new Material(blanco);
        if (rojo.HasProperty("_Color")) rojo.SetColor("_Color", Color.red);
        if (rojo.HasProperty("_BaseColor")) rojo.SetColor("_BaseColor", Color.red);
        var copia = (GameObject)PrefabUtility.InstantiatePrefab(original);
        bool guardada = false;
        try
        {
            AssetDatabase.CreateAsset(rojo, rutaMaterial);
            foreach (Renderer renderer in copia.GetComponentsInChildren<Renderer>(true))
            {
                var materiales = renderer.sharedMaterials;
                for (int i = 0; i < materiales.Length; i++)
                    if (materiales[i] == blanco) materiales[i] = rojo;
                renderer.sharedMaterials = materiales;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            var nueva = PrefabUtility.SaveAsPrefabAsset(copia, ruta);
            guardada = nueva != null;
            if (!guardada) throw new System.InvalidOperationException("No se pudo guardar el prefab rojo.");
            Selection.activeObject = nueva;
            EditorGUIUtility.PingObject(nueva);
            Debug.Log("Pieza roja creada en " + ruta, nueva);
        }
        finally
        {
            Object.DestroyImmediate(copia);
            if (!guardada) AssetDatabase.DeleteAsset(rutaMaterial);
        }
    }
}
