#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using UnityEngine;
using UnityEditor;

// Configura el modo fuera de Play, registra la revisión y observa las señales sin forzar marcas.
/// <summary>
/// Configura la modalidad de conexión y compara la detección local con la señal física normalizada.
/// </summary>
/// <remarks>
/// Abrir TFG → Contraste de senales. Fuera de Play se configura la conexión y se ejecutan
/// escenarios sintéticos. En Play se puede observar un sensor compatible. El banco lógico está
/// separado del control de recepción. Exportar las muestras y el historial antes de cerrar o
/// recompilar. La revisión y el rearme requieren una sesión de solo lectura.
/// </remarks>
public sealed class ContrasteSenalesTFG : EditorWindow
{
    MonoBehaviour sensor;
    string ensayo = "", observacion = "";
    bool comparable, verificada;
    Vector2 scroll;
    readonly List<string[]> registros = new List<string[]>();
    readonly List<string[]> banco = new List<string[]>();
    string aviso = "";
    [MenuItem("TFG/Contraste de senales")]
    static void Abrir() { GetWindow<ContrasteSenalesTFG>("Contraste TFG"); }
    void OnInspectorUpdate() { Repaint(); }

    static string B(bool x) { return x ? "1" : "0"; }
    static string Ruta(Transform t) { return t.parent == null ? t.name : Ruta(t.parent)+"/"+t.name; }
    /// <summary>
    /// Normaliza la polaridad y calcula OR y XOR para la muestra. Si no es comparable deja la XOR
    /// sin dictamen.
    /// </summary>
    static string[] Evaluar(bool bruto, bool bajo, bool valido, bool local, bool comparar)
    {
        if (!valido) return new []{"","","","Sin lectura fisica valida"};
        bool fisico = bruto != bajo;
        return new []{B(fisico), B(fisico || local), comparar ? B(fisico ^ local) : "",
            !comparar ? "No comparable" : fisico == local ? "Coinciden" :
            fisico ? "Solo fisico" : "Solo virtual"};
    }
    static SerializedProperty Campo(SerializedObject obj,string nombre)
    {
        var p=obj.FindProperty(nombre);
        if (p==null) throw new InvalidOperationException("Campo no encontrado: "+nombre);
        return p;
    }
    /// <summary>
    /// Identifica la marca y lee el estado local sin recurrir a la señal combinada del componente.
    /// </summary>
    static bool LeerLocal(MonoBehaviour s, out int bit, out bool bajo)
    {
        if (s==null || !s.isActiveAndEnabled || !s.gameObject.scene.IsValid())
            throw new InvalidOperationException("Seleccioná un sensor activo de la escena.");
        var so=new SerializedObject(s);
        so.Update();
        bajo=false;
        if (s is SensorInductivo)
        {
            bit=Campo(so,"entradaPlc").intValue;
            if (bit!=100 && bit!=103) throw new InvalidOperationException("Revisá la marca del inductivo.");
            return Campo(so,"detectandoMetal").boolValue;
        }
        if (s is SensorCapacitivo)
        {
            bit=104;
            if (((SensorCapacitivo)s).capasDetectables.value==0) throw new InvalidOperationException("Sin capas detectables.");
            return ((SensorCapacitivo)s).PresenciaLocal;
        }
        var h=s as HazEstacion;
        if (h==null || h.salidaHaz==null || h.llegadaHaz==null ||
            (h.salidaHaz.position-h.llegadaHaz.position).sqrMagnitude<0.000001f)
            throw new InvalidOperationException("Tipo no compatible o haz sin extremos válidos.");
        bajo=Campo(so,"activoEnCero").boolValue;
        if(s is SensorFotoelectrico)
        {
            bit=114;
            bajo=LectorModbusM100.Actual==null || LectorModbusM100.Actual.HazActivoEnCero;
            if (((SensorFotoelectrico)s).capasDetectables.value==0) throw new InvalidOperationException("Sin capas detectables.");
        }
        else if(s is SensorPinPlataforma)
        {
            bit=108;
            if (!((SensorPinPlataforma)s).Configurado) throw new InvalidOperationException("Referencia sin configurar.");
        }
        else if(s is SensorParadaBanda)
        {
            bit=113;
            if (!((SensorParadaBanda)s).LecturaValida) throw new InvalidOperationException("Sin lectura local válida en banda.");
        }
        else if(s is SensorAlmacen)
        {
            bit=Campo(so,"bitPlc").intValue;
            if ((bit!=115 && bit!=116) || !((SensorAlmacen)s).LecturaValida)
                throw new InvalidOperationException("Revisá la marca y la lectura local del almacén.");
        }
        else throw new InvalidOperationException("Sensor no compatible.");
        return Campo(so,"hazInterrumpido").boolValue;
    }

    private static string MostrarNombresDeSensores(string mensaje)
    {
        return EtiquetasEstacion.Mostrar(mensaje);
    }

    private string NombreSensorObservado(int bit)
    {
        return EtiquetasEstacion.Canal(bit) + " | Objeto " + sensor.gameObject.name;
    }

    private LectorModbusM100 configuracion;
    private string revision = "", avisoRevision = "";
    private readonly List<string[]> pruebasEntrada = new List<string[]>();
    /// <summary>
    /// Separa la configuración anterior a Play de las opciones de observación, revisión y
    /// exportación de la sesión.
    /// </summary>
    private void PanelEntrada()
    {
        EditorGUILayout.LabelField("Recepción del portapiezas",EditorStyles.boldLabel);
        if (!Application.isPlaying)
        {
            configuracion = (LectorModbusM100)EditorGUILayout.ObjectField("Conexión de la escena",
                configuracion,typeof(LectorModbusM100),true);
            if (configuracion != null && configuracion.gameObject.scene.IsValid())
            {
                var so = new SerializedObject(configuracion);
                so.Update();
                EditorGUILayout.PropertyField(so.FindProperty("usarPlc"));
                EditorGUILayout.PropertyField(so.FindProperty("modalidad"));
                EditorGUILayout.PropertyField(so.FindProperty("polaridadEntrada"));
                EditorGUILayout.PropertyField(so.FindProperty("margenConfirmacion"),new GUIContent("Margen F/V (s)"));
                so.ApplyModifiedProperties();
                EditorGUILayout.HelpBox("Prueba solo lee entradas. Funcional permite las salidas existentes, incluso los mandos manuales. El margen debe justificarse por ensayo.",MessageType.Warning);
            }
            if (GUILayout.Button("Ensayar recepción sin PLC")) EnsayarEntrada();
            if (pruebasEntrada.Count > 0)
            {
                int n = pruebasEntrada.Count(x=>x[3]=="OK");
                EditorGUILayout.HelpBox(n+"/"+pruebasEntrada.Count+" escenarios sintéticos correctos.",
                    n==pruebasEntrada.Count ? MessageType.Info : MessageType.Error);
                if (GUILayout.Button("Exportar escenarios de recepción"))
                    Guardar(pruebasEntrada,"Recepcion_sintetica","origen,escenario,resultado,verificacion");
            }
            return;
        }
        var plc = LectorModbusM100.Actual;
        var control = ControlSecuencia.Actual;
        if (plc == null || !plc.UsarPlc) { EditorGUILayout.LabelField("Autónomo"); return; }
        EditorGUILayout.LabelField(MostrarNombresDeSensores(plc.SoloLectura ? "Solo lectura · " + plc.MotivoLectura : "Funcional · admite mandos"), EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField(MostrarNombresDeSensores(plc.Estado), EditorStyles.wordWrappedLabel);
        if (control==null) return;
        if (!string.IsNullOrEmpty(control.AvisoInicio)) EditorGUILayout.HelpBox(MostrarNombresDeSensores(control.AvisoInicio),MessageType.Warning);
        if (!string.IsNullOrEmpty(control.Alerta)) EditorGUILayout.HelpBox(MostrarNombresDeSensores(control.Alerta),MessageType.Error);
        if (control.SistemaIniciado)
        {
            EditorGUILayout.LabelField(MostrarNombresDeSensores(control.Etapa), EditorStyles.wordWrappedLabel);
            EditorGUILayout.HelpBox(MostrarNombresDeSensores(control.DiagnosticoEntrada), MessageType.Info);
            string eventosPorSensor = control.EventosEntrada.Replace("   EV-01", "\nEV-01");
            EditorGUILayout.HelpBox(MostrarNombresDeSensores(eventosPorSensor), MessageType.Info);
        }
        if (ControlSecuencia.RevisionPendiente)
        {
            EditorGUILayout.HelpBox(MostrarNombresDeSensores(ControlSecuencia.MotivoPendiente),MessageType.Error);
            if (!plc.SoloLectura || control.SistemaIniciado)
                EditorGUILayout.HelpBox("Exportá antes de salir. La revisión y el rearme requieren una nueva sesión de solo lectura.",MessageType.Info);
            else
            {
                revision=EditorGUILayout.TextField("Revisión efectuada",revision);
                using(new EditorGUI.DisabledScope(!plc.Lista || string.IsNullOrWhiteSpace(revision)))
                    if(GUILayout.Button("Registrar revisión"))
                    {
                        avisoRevision=control.RegistrarRevision(revision) ? "Revisión registrada en memoria." : "Revisá la conexión.";
                        revision="";
                    }
                using(new EditorGUI.DisabledScope(!control.RevisionRegistrada))
                    if(GUILayout.Button("Rearmar sin iniciar"))
                        avisoRevision=control.RearmarEntrada() ? "Rearmado. Se conserva la sesión de solo lectura." :
                            "Comprobá enlace, polaridad, sensores libres y reposo local.";
            }
        }
        if(avisoRevision!="") EditorGUILayout.HelpBox(avisoRevision,MessageType.Info);
        if(control.RegistrosEntrada>0 && GUILayout.Button("Exportar recepción ("+control.RegistrosEntrada+")"))
            Guardar(new List<string[]>(control.CopiarHistorial()),"Recepcion_conectada",
                "utc_unity,escena,intento,tiempo_s,accion,nota,margen_s,total_s,ev15_activo_cero,haz_f,haz_v,tope_f,tope_v,evento_hf,evento_hv,evento_tf,evento_tv");
    }

    /// <summary>
    /// Ejecuta los escenarios sintéticos de recepción en memoria sin abrir un enlace con el PLC.
    /// </summary>
    private void EnsayarEntrada()
    {
        pruebasEntrada.Clear();
        // Paso de tiempo sintético, con límite total 8 y margen 2. Sin acceso a objetos de escena.
        Ensayo("Virtual primero y haz liberado","1v 2- 3f 4T 5U","permiso");
        Ensayo("Físico primero","1f 2v 3V 4U","permiso");
        Ensayo("Ambos por etapa","1b 2U","permiso");
        Ensayo("Solo haz virtual","1v 3-","EV-15 sin paso físico");
        Ensayo("Solo haz físico","1f 3-","EV-15 sin paso virtual");
        Ensayo("Sin paso","8-","EV-15 sin paso en ambas");
        Ensayo("Lectura vencida","1b 2x","Lectura inválida");
        Ensayo("Falta llegada virtual","1b 2T 4T","EV-01 sin presencia virtual");
        Ensayo("Falta llegada física","1b 2V 4V","EV-01 sin presencia física");
        Ensayo("Sin llegada","1b 8-","EV-01 sin llegada");
        Ensayo("Activación tardía tras alerta","1v 3v 4b 5U","EV-15 sin paso físico");
        Ensayo("Llegada prematura","1T","EV-01 antes");
        Ensayo("Pérdida de presencia","1b 2T 3V","EV-01 perdió");
        Ensayo("Fuera de margen sin muestra intermedia","1v 4f","EV-15 sin paso físico");
        Ensayo("En el límite total","6b 7T 8U","permiso");
        Ensayo("Fuera del límite total","6b 7T 9U","EV-01 sin presencia virtual");
        Ensayo("Aún sin permiso","1b 2T","espera");
        Ensayo("Tiempo regresivo","2b 1U","Tiempo de observación");
    }

    /// <summary>
    /// Decodifica una serie de muestras y comprueba el resultado de la misma clase Recepcion usada
    /// por la escena.
    /// </summary>
    private void Ensayo(string nombre,string serie,string esperado)
    {
        var e=new ControlSecuencia.Recepcion();
        e.Iniciar(2f,8f);
        foreach (var m in serie.Split(' '))
        {
            char a=m[1];
            e.Evaluar(m[0]-'0',a!='x',a=='f'||a=='b',a=='v'||a=='b',a=='T'||a=='U',a=='V'||a=='U');
        }
        string real=e.fallo ?? (e.permiso?"permiso":"espera");
        bool bien=real.StartsWith(esperado,StringComparison.Ordinal) && e.permiso==(esperado=="permiso");
        pruebasEntrada.Add(new []{"Sintetico",nombre,real,bien?"OK":"REVISAR"});
    }

    void OnGUI()
    {
        scroll=EditorGUILayout.BeginScrollView(scroll);
        PanelEntrada();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Banco lógico sin comunicación",EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Datos sintéticos. Se puede ejecutar fuera de Play. No inyecta estados en la escena.",MessageType.Info);
        if (GUILayout.Button("Evaluar casos lógicos")) Probar();
        if (banco.Count>0)
        {
            EditorGUILayout.LabelField(aviso);
            if(GUILayout.Button("Exportar banco lógico")) Guardar(banco,"Banco_logico",
                "origen,bruto,activo_en_cero,valido,virtual,comparable,fisico,or_teorico,xor,estado,verificacion");
        }
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Observación de una señal en Play",EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("La comparación instantánea es informativa. En modo funcional la escena puede enviar mandos. No fuerces entradas.",MessageType.Warning);
        EditorGUI.BeginChangeCheck();
        sensor=(MonoBehaviour)EditorGUILayout.ObjectField("Componente sensor",sensor,typeof(MonoBehaviour),true);
        ensayo=EditorGUILayout.TextField("ID del estímulo",ensayo);
        if (EditorGUI.EndChangeCheck()) {comparable=false;verificada=false;}
        observacion=EditorGUILayout.TextField("Evidencia / notas",observacion);
        verificada=EditorGUILayout.ToggleLeft("Polaridad y canal contrastados con el PLC",verificada);
        comparable=EditorGUILayout.ToggleLeft("Mismo evento, misma etapa y estados estabilizados",comparable);
        if(!Application.isPlaying) EditorGUILayout.LabelField("Sin captura de escena fuera de Play.");
        else if (EditorApplication.isPaused) EditorGUILayout.LabelField("Captura suspendida durante la pausa.");
        else
        {
            try { Mostrar(); }
            catch(InvalidOperationException e) { EditorGUILayout.HelpBox(MostrarNombresDeSensores(e.Message), MessageType.Warning); }
        }
        EditorGUILayout.LabelField("Registros manuales en memoria: "+registros.Count);
        if (registros.Count>0 && GUILayout.Button("Exportar observaciones"))
            Guardar(registros,"Observaciones_senales",
                "utc_captura,escena,etapa,ensayo,sensor,marca,activo_en_cero,valida,bruto,virtual,fisico_normalizado,or_teorico,xor,estado,polaridad_verificada,evento_comparable,notas");
        EditorGUILayout.HelpBox("Exportá antes de cerrar o recompilar. La hora es de captura del editor. No mide la latencia del PLC.",MessageType.Info);
        EditorGUILayout.EndScrollView();
    }

    /// <summary>
    /// Muestra ambas fuentes y registra la muestra a petición del usuario junto con su contexto.
    /// </summary>
    void Mostrar()
    {
        int bit; bool bajo,bruto=false;
        bool v=LeerLocal(sensor,out bit,out bajo);
        var plc=LectorModbusM100.Actual;
        bool conectado=plc!=null && plc.UsarPlc;
        bool ok=conectado && plc.Lista && plc.IntentarLeerBit(bit,out bruto);
        bool polaridadDisponible=bit!=114 || (plc!=null && plc.HazVerificado);
        string[] x=Evaluar(bruto,bajo,ok && polaridadDisponible,v,verificada && comparable);
        if (ok && !polaridadDisponible) x[3]="EV-15 sin polaridad definida. Solo dato bruto.";
        if(!conectado) x[3]="Solo virtual / sin PLC configurado";
        string marca="%M"+bit;
        string ruta=Ruta(sensor.transform);
        string fase=ControlSecuencia.Actual!=null ? ControlSecuencia.Actual.Etapa : "Sin controlador";
        EditorGUILayout.LabelField(marca+"   ·   "+(!polaridadDisponible?"Polaridad pendiente":bajo?"Activa en cero":"Activa en uno"));
        EditorGUILayout.LabelField("Bruto PLC",ok?B(bruto):"Sin dato");
        EditorGUILayout.LabelField("Físico normalizado",ok && polaridadDisponible?x[0]:"Sin dato");
        EditorGUILayout.LabelField("Local de Unity",B(v));
        EditorGUILayout.LabelField("OR teórico",ok?x[1]:"Sin dato");
        EditorGUILayout.LabelField("XOR",x[2]==""?"Sin dictamen":x[2]);
        string mensajeObservacion = NombreSensorObservado(bit) + "\n" +
            (ok && !polaridadDisponible ? "Polaridad sin verificar. Lectura bruta disponible." : x[3]);
        EditorGUILayout.HelpBox(mensajeObservacion,x[2]=="1"?MessageType.Warning:MessageType.Info);
        using(new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(ensayo)))
            if(GUILayout.Button("Registrar esta muestra"))
                registros.Add(new []{DateTime.UtcNow.ToString("o"),sensor.gameObject.scene.path,fase,ensayo,ruta,marca,polaridadDisponible?B(bajo):"",B(ok),ok?B(bruto):"",B(v),x[0],x[1],x[2],x[3],B(verificada && polaridadDisponible),B(comparable && polaridadDisponible),observacion});
    }

    void Probar()
    {
        banco.Clear(); int aciertos=0;
        string[] esperado={"000","011","111","110"};
        for(int i=0;i<10;i++)
        {
            int k=i%4;
            bool bajo=i>=4 && i<8, valido=i!=8, comparar=i!=9;
            bool bruto=bajo ? k<2 : k>=2, local=k%2==1;
            var x=Evaluar(bruto,bajo,valido,local,comparar);
            bool bien=i<8 ? x[0]+x[1]+x[2]==esperado[k] :
                i==8 ? x[0]=="" && x[1]=="" && x[2]=="" && x[3]=="Sin lectura fisica valida" :
                x[0]=="0" && x[1]=="1" && x[2]=="" && x[3]=="No comparable";
            if(bien) aciertos++;
            banco.Add(new []{"Sintetico",valido?B(bruto):"",B(bajo),B(valido),B(local),B(comparar),x[0],x[1],x[2],x[3],bien?"OK":"REVISAR"});
        }
        aviso=aciertos+"/10 verificaciones lógicas. Sin datos de planta.";
    }
    static string Escapar(string s)
    {
        s=s??"";
        if(s.Length>0 && "=+-@".IndexOf(s[0])>=0) s="'"+s;
        return "\""+s.Replace("\"","\"\"")+"\"";
    }
    static void Guardar(List<string[]> datos,string nombre,string encabezado)
    {
        string p=EditorUtility.SaveFilePanel("Exportar CSV","",nombre,"csv");
        if(string.IsNullOrEmpty(p)) return;
        try
        {
            var sb=new StringBuilder();sb.AppendLine(encabezado);
            foreach(var r in datos) sb.AppendLine(string.Join(",",r.Select(Escapar).ToArray()));
            File.WriteAllText(p,sb.ToString(),new UTF8Encoding(true));
        }
        catch(Exception ex) { EditorUtility.DisplayDialog("No se guardó el CSV",ex.Message,"Aceptar"); }
    }
}
#endif
