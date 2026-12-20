using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Mide una abertura interior o dimensión exterior mediante dos impactos sobre los colliders
/// seleccionados.
/// </summary>
/// <remarks>
/// Abrir TFG → Medicion dimensional fuera de Play. Definir grupo, referencia, eje, alcance y
/// procedimiento. Revisar los dos puntos dibujados en Scene antes de registrar la cota. El CSV
/// conserva los contactos, la dirección y la distancia en unidades de Unity.
/// </remarks>
public sealed class MedicionDimensionalEditor : EditorWindow
{
    enum Modo { AberturaInterior, AnchoExterior }
    enum Eje { X, Y, Z }
    GameObject grupo;
    Transform referencia;
    Transform marco;
    Vector3 origen;
    Eje eje = Eje.X;
    Modo modo;
    float alcance = 5f;
    string cota = "I05-Almacen1";
    string postura = "";
    string mensaje = "Seleccione un grupo y un punto de referencia.";
    bool hayResultado;
    Vector3 p1, p2, normal1, normal2;
    float ancho;
    Collider col1, col2;
    string[] ultimaFila;
    readonly List<string[]> filas = new List<string[]>();
    Vector2 scroll;

    [MenuItem("TFG/Medicion dimensional")]
    static void Abrir() { GetWindow<MedicionDimensionalEditor>("Medición TFG"); }
    void OnEnable() { SceneView.duringSceneGui += Dibujar; }
    void OnDisable() { SceneView.duringSceneGui -= Dibujar; }
    Vector3 Centro { get { return referencia != null ? referencia.position : origen; } }
    Vector3 Direccion
    {
        get
        {
            Vector3 d = eje == Eje.X ? Vector3.right : eje == Eje.Y ? Vector3.up : Vector3.forward;
            return marco == null ? d : marco.TransformDirection(d).normalized;
        }
    }
    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("Medición por colisionadores", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Solo lectura. Usar fuera del modo Play. Asigne exclusivamente los objetos que delimitan la cota y compruebe los dos contactos dibujados.", MessageType.Info);
        EditorGUI.BeginChangeCheck();
        cota = EditorGUILayout.TextField("ID de cota", cota);
        postura = EditorGUILayout.TextField("Sección / postura", postura);
        grupo = (GameObject)EditorGUILayout.ObjectField("Grupo de colisionadores", grupo, typeof(GameObject), true);
        if (GUILayout.Button("Usar objeto seleccionado como grupo") && Selection.activeGameObject != null)
            grupo = Selection.activeGameObject;
        referencia = (Transform)EditorGUILayout.ObjectField("Punto auxiliar (opcional)", referencia, typeof(Transform), true);
        if (referencia == null)
            origen = EditorGUILayout.Vector3Field("Origen global", origen);
        else
            EditorGUILayout.Vector3Field("Posición global del punto", referencia.position);
        marco = (Transform)EditorGUILayout.ObjectField("Orientación (vacío = global)", marco, typeof(Transform), true);
        eje = (Eje)EditorGUILayout.EnumPopup("Eje de medida", eje);
        modo = (Modo)EditorGUILayout.EnumPopup("Procedimiento", modo);
        alcance = EditorGUILayout.FloatField("Alcance por lado", alcance);
        if (EditorGUI.EndChangeCheck()) { hayResultado = false; SceneView.RepaintAll(); }
        EditorGUILayout.HelpBox(modo == Modo.AberturaInterior ?
            "Sitúe el punto dentro del ESPACIO LIBRE de la boca. Dos rayos buscan las paredes opuestas. El punto no debe estar dentro de material sólido." :
            "Sitúe el punto en la sección de la pieza. Los extremos a +/- alcance deben quedar fuera de toda la pieza. Dos rayos desde fuera miden su ancho en esa línea.", MessageType.None);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            if (GUILayout.Button("Medir")) Medir();
        EditorGUILayout.HelpBox(mensaje, hayResultado ? MessageType.Info : MessageType.Warning);
        if (hayResultado && (col1 == null || col2 == null)) hayResultado = false;
        if (hayResultado)
        {
            EditorGUILayout.LabelField("Distancia en Unity", F(ancho));
            EditorGUILayout.LabelField("Contacto -", Ruta(col1.transform));
            EditorGUILayout.LabelField("Contacto +", Ruta(col2.transform));
            EditorGUILayout.Vector3Field("Punto - (global)", p1);
            EditorGUILayout.Vector3Field("Punto + (global)", p2);
            EditorGUILayout.LabelField("Revise la línea cian y los puntos amarillos en Scene.");
        }
        // Cada registro toma una medición nueva para no guardar impactos de una postura anterior.
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            if (GUILayout.Button("Medir y añadir lectura (si los contactos son correctos)"))
            {
                Medir();
                if (hayResultado) filas.Add(ultimaFila);
            }
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Lecturas en memoria", filas.Count.ToString());
        using (new EditorGUI.DisabledScope(filas.Count == 0))
        {
            if (GUILayout.Button("Exportar CSV")) Exportar();
            if (GUILayout.Button("Borrar lecturas de esta ventana") &&
                EditorUtility.DisplayDialog("Mediciones", "¿Borrar los registros de esta sesión?", "Borrar", "Cancelar"))
                filas.Clear();
        }
        EditorGUILayout.EndScrollView();
    }

    /// <summary>
    /// Busca el primer contacto válido sobre el conjunto de colliders que delimita la cota.
    /// </summary>
    static bool Impacto(Collider[] cs, Vector3 o, Vector3 d, float alcance, out RaycastHit mejor, out Collider objeto)
    {
        mejor = default(RaycastHit);
        objeto = null;
        float minimo = alcance;
        foreach (Collider cc in cs)
        {
            RaycastHit h;
            if (cc.Raycast(new Ray(o, d), out h, alcance) && (objeto == null || h.distance < minimo))
            { mejor = h; objeto = cc; minimo = h.distance; }
        }
        return objeto != null;
    }
    /// <summary>
    /// Traza dos rayos en sentidos opuestos y comprueba que los puntos encierren la referencia
    /// antes de calcular la distancia.
    /// </summary>
    void Medir()
    {
        hayResultado = false;
        try
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Salir del modo Play.");
            if (grupo == null || !grupo.scene.IsValid() || string.IsNullOrWhiteSpace(cota) ||
                !(alcance > 0f) || float.IsInfinity(alcance))
                throw new InvalidOperationException("Seleccione un grupo de escena, ID y alcance positivo.");
            Collider[] cs = grupo.GetComponentsInChildren<Collider>(false)
                .Where(cc => cc.enabled && !cc.isTrigger && cc.gameObject.activeInHierarchy).ToArray();
            if (cs.Length == 0) throw new InvalidOperationException("No hay colisionadores activos y sólidos en el grupo.");
            Physics.SyncTransforms();
            Vector3 o = Centro, d = Direccion;
            float r = alcance;
            if (modo == Modo.AnchoExterior)
            {
                // Lanzar desde fuera. Comprobación conservadora con las envolventes: los
                // extremos deben estar fuera de todas ellas, incluso si el sólido es cóncavo.
                Vector3 low = o - d * r, high = o + d * r;
                if (cs.Any(cc => cc.bounds.Contains(low) || cc.bounds.Contains(high)))
                    throw new InvalidOperationException("Alcance insuficiente: un extremo está dentro de una envolvente. Aumente el alcance.");
            }
            Vector3 o1 = modo == Modo.AberturaInterior ? o : o - d * r;
            Vector3 o2 = modo == Modo.AberturaInterior ? o : o + d * r;
            Vector3 d1 = modo == Modo.AberturaInterior ? -d : d;
            Vector3 d2 = modo == Modo.AberturaInterior ? d : -d;
            RaycastHit h1, h2;
            if (!Impacto(cs, o1, d1, r, out h1, out col1) ||
                !Impacto(cs, o2, d2, r, out h2, out col2))
                throw new InvalidOperationException("Falta un impacto. Revise sección, eje, alcance, normales y colisionadores (convexidad). No se registra una distancia.");
            p1 = h1.point; p2 = h2.point; normal1 = h1.normal; normal2 = h2.normal;
            ancho = Vector3.Dot(p2-p1, d);
            if (!(ancho > 0.000001f) || Vector3.Dot(p1-o,d) >= 0f || Vector3.Dot(p2-o,d) <= 0f)
                throw new InvalidOperationException("Los contactos no delimitan el punto de referencia por lados opuestos.");
            hayResultado = true;
            mensaje = "Dos impactos encontrados. Compruebe que pertenecen a las caras funcionales.";
            if (cs.OfType<MeshCollider>().Any(m => m.convex))
                mensaje += " Hay MeshCollider convexos: se mide la geometría de colisión, que puede cerrar cavidades.";
            if (Mathf.Abs(Vector3.Dot(normal1,d)) < 0.8f || Mathf.Abs(Vector3.Dot(normal2,d)) < 0.8f)
                mensaje += " Hay contacto oblicuo: compruebe si la sección es la correcta.";
            ultimaFila = new [] { cota, postura, modo.ToString(), grupo.scene.path, Ruta(grupo.transform),
                Ruta(col1.transform), Tipo(col1), Ruta(col2.transform), Tipo(col2),
                V(o), V(d), F(r), V(p1), V(p2), V(normal1), V(normal2), F(ancho),
                DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture), Application.unityVersion };
        }
        catch (Exception ex) { mensaje = ex.Message; hayResultado = false; }
        SceneView.RepaintAll();
    }
    static string Tipo(Collider c)
    {
        MeshCollider m = c as MeshCollider;
        return m == null ? c.GetType().Name : "MeshCollider " + (m.convex ? "convex" : "non-convex");
    }
    static string Ruta(Transform t)
    {
        if (t == null) return "";
        return t.parent == null ? t.name : Ruta(t.parent) + "/" + t.name;
    }
    static string F(float f) { return f.ToString("G9", CultureInfo.InvariantCulture); }
    static string V(Vector3 v) { return F(v.x)+" "+F(v.y)+" "+F(v.z); }
    void Dibujar(SceneView scene)
    {
        if (!hayResultado || col1 == null || col2 == null) return;
        // Es una fotografía de la última lectura. No modifica objetos.
        Color anterior = Handles.color;
        Handles.color = Color.cyan; Handles.DrawLine(p1,p2);
        Handles.color = Color.yellow;
        Handles.SphereHandleCap(0,p1,Quaternion.identity,HandleUtility.GetHandleSize(p1)*0.07f,EventType.Repaint);
        Handles.SphereHandleCap(0,p2,Quaternion.identity,HandleUtility.GetHandleSize(p2)*0.07f,EventType.Repaint);
        Handles.Label((p1+p2)*0.5f, F(ancho)+" U (ultima lectura)");
        Handles.color = anterior;
    }
    static string Csv(string s) { return "\"" + (s ?? "").Replace("\"","\"\"") + "\""; }
    /// <summary>
    /// Guarda en CSV las cotas registradas, las rutas de los objetos y la geometría de cada
    /// medición.
    /// </summary>
    void Exportar()
    {
        string ruta = EditorUtility.SaveFilePanel("Guardar lecturas", "", "Cotas_Unity", "csv");
        if (string.IsNullOrEmpty(ruta)) return;
        var sb = new StringBuilder();
        sb.AppendLine("cota,postura,modo,escena,grupo,contacto_menos,tipo_menos,contacto_mas,tipo_mas,origen_xyz,eje_xyz,alcance,punto_menos_xyz,punto_mas_xyz,normal_menos_xyz,normal_mas_xyz,distancia_U,fecha_utc,unity_version");
        foreach (string[] f in filas) sb.AppendLine(string.Join(",",f.Select(Csv).ToArray()));
        try { File.WriteAllText(ruta,sb.ToString(),new UTF8Encoding(true)); mensaje = "CSV guardado: " + ruta; }
        catch (Exception e) { EditorUtility.DisplayDialog("Error al guardar", e.Message, "Cerrar"); }
    }
}
