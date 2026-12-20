using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Criterio = ConfiguracionClasificacion.Criterio;
using Almacen = ConfiguracionClasificacion.Almacen;
using ColorPieza = SensorColor.ColorPieza;
using MaterialPieza = MedicionesMesa.MaterialPieza;
using EtapaMesa = ControlPlataforma.Etapa;

/// <summary>
/// Ejecuta los casos C1 a C9, aplica perturbaciones reproducibles y exporta el resultado por
/// corrida y por pieza.
/// </summary>
/// <remarks>
/// Usar una escena guardada en Scenes In Build con el PLC desactivado, un montaje de pruebas
/// activo, referencias de carga y prefabs dinámicos. Los archivos se guardan en
/// Application.persistentDataPath. Conservar la semilla, el orden del muestreo y la configuración
/// de la escena al comparar campañas.
/// </remarks>
public sealed class PruebasMonteCarlo : MonoBehaviour
{
    /// <summary>
    /// Asocia un prefab dinámico con la masa nominal en kilogramos de esa variante.
    /// </summary>
    [Serializable]
    private class Variante
    {
        public Rigidbody prefab;
        [Min(0.001f)] public float masaKg;
    }

    [SerializeField] private ControlSecuencia sistema;
    [SerializeField] private Rigidbody portapiezas, piezaOriginalIzquierda;
    [SerializeField] private Transform posicionPiezaIzquierda;
    [UnityEngine.Serialization.FormerlySerializedAs("posicionBandejaC4")]
    [SerializeField] private Transform posicionBandejaC5;
    [SerializeField] private Collider[] contactosPatas, contactosBanda1;
    [SerializeField] private ArrastreBanda[] arrastres;
    [SerializeField] private Variante metal18, plastico15, alturaFuera;
    [Tooltip("C7 y C9: roja metálica de 18 mm. S2 del informe admite la altura y S3 rechaza el color.")]
    [SerializeField] private Rigidbody rojaMetal18;
    [SerializeField, Min(0.01f)] private float masaBandejaKg;
    [SerializeField, Min(0.01f)] private float retardoNominalPiston = .1f;
    [SerializeField, Min(1f)] private float segundosSinProgreso = 30f;
    [SerializeField, Range(1, 9)] private int casoInicial = 1, casoFinal = 9;
    [SerializeField, Range(1, 45)] private int corridasPorCaso = 45;
    [SerializeField] private int semilla = 2026;
    [Tooltip("Exige una lectura válida de brillo en S4. El campo conserva el nombre histórico de la escena.")]
    [SerializeField] private bool exigirLecturaS5 = true;

    private enum Tipo { Metal18, Plastico15, Fuera19, Roja18, Vacio }
    private static readonly Tipo[] variantesC9 = { Tipo.Metal18, Tipo.Plastico15, Tipo.Fuera19, Tipo.Roja18 };
    /// <summary>
    /// Agrupa los sorteos, la identidad y las observaciones de una posición del lote.
    /// </summary>
    private sealed class Pieza
    {
        public Tipo tipo;
        public Rigidbody prefab, cuerpo;
        public float masa, dx, dz;
        public Vector3 com, desplazamientoCom;
        public int estaciones;
        public bool ordenCorrecto = true, accionGrua, identidadIncorrecta;
        public bool retiro, registrada;
        public string etapas = "", ultimaEtapa, entrada;
        public float progreso, inicioRetiro;
        public int base1, base2;
    }

    private static PruebasMonteCarlo ejecutor;
    private MedicionesMesa mesa;
    private SecuenciaInspeccion brazo;
    private SecuenciaGrua grua;
    private Pieza[] plan;
    private int caso, corrida, seed, indice, visitadas, inicial1, inicial2, ciclosBase;
    private Pieza Actual => plan[indice];
    private bool terminado, resultado;
    private string motivo, rutaDetalle;
    // Contrato histórico del CSV. S3_Altura equivale a S2 y S4_Color a S3 en el informe.
    // s5_leido guarda el brillo de S4 y s6_presencia la confirmación capacitiva de S5.
    private string RechazoMedido => mesa.AlturaFueraDeLimites ? "S3_Altura" :
        mesa.ColorFueraDeAdmision ? "S4_Color" : "";
    private float masaBandeja, factorVelocidad, retardo, dinamica, estatica;

    // C3 completa la rama de altura para la pieza de 15 mm. C9 corresponde a los lotes.
    private const int C3 = 3;
    private static string NombreCaso(int c) => "C" + c;

    [ContextMenu("C3 - Diagnostico de 15 mm (1 corrida)")]
    private void DiagnosticoAltura15() => IniciarC3(true);

    [ContextMenu("C3 - Altura de 15 mm (45 corridas)")]
    private void CampanaAltura15() => IniciarC3(false);

    private void IniciarC3(bool piloto)
    {
        if (!Application.isPlaying || ejecutor != null)
        {
            Debug.LogWarning("C3 requiere Play y ninguna otra campaña en curso.", this);
            return;
        }
        int escena = gameObject.scene.buildIndex;
        string error = Validar(C3, C3);
        if (escena < 0 || !string.IsNullOrEmpty(error))
        {
            Debug.LogError(escena < 0 ? "Añade la escena guardada a Scenes In Build." : error, this);
            return;
        }
        // El bloque original reserva 45 semillas por perfil. El piloto queda fuera del bloque formal.
        if (semilla < 0 || semilla > int.MaxValue - 405)
        {
            Debug.LogError("Elige una semilla base entre 0 y 2147483242.", this);
            return;
        }
        ejecutor = new GameObject("Monte Carlo C3").AddComponent<PruebasMonteCarlo>();
        DontDestroyOnLoad(ejecutor.gameObject);
        ejecutor.StartCoroutine(ejecutor.Campana(escena, C3, C3, piloto ? 1 : 45, semilla, piloto));
    }

    /// <summary>
    /// Contrasta los patrones de 15 y 18 mm, la tolerancia, los límites de S2 y el destino
    /// previstos en el protocolo C3.
    /// </summary>
    private static bool ParametrosC3(ConfiguracionClasificacion regla, SensorAltura sensor)
    {
        // Verifica, sin escribir, la configuración especificada por el protocolo.
        return regla != null && sensor != null && sensor.isActiveAndEnabled &&
            regla.CriterioActual == Criterio.Altura &&
            regla.Patron15 == 1.100f && regla.Patron18 == 1.205f && regla.Tolerancia == 0.010f &&
            sensor.alturaMinima == 1.100f && sensor.alturaMaxima == 1.208f &&
            regla.AlmacenPara(ConfiguracionClasificacion.Categoria.Altura15mm) == Almacen.Almacen1;
    }

    [ContextMenu("Ejecutar pruebas Monte Carlo")]
    private void Ejecutar()
    {
        if (!Application.isPlaying || ejecutor != null) return;
        int escena = gameObject.scene.buildIndex;
        string error = Validar(casoInicial, casoFinal);
        if (escena < 0 || !string.IsNullOrEmpty(error))
        {
            Debug.LogError(escena < 0 ? "Añade esta escena guardada a Scenes In Build." : error, this);
            return;
        }
        ejecutor = new GameObject("Ejecución Monte Carlo").AddComponent<PruebasMonteCarlo>();
        DontDestroyOnLoad(ejecutor.gameObject);
        ejecutor.StartCoroutine(ejecutor.Campana(escena, casoInicial, casoFinal, corridasPorCaso, semilla));
    }

    private static bool PrefabValido(Rigidbody p) => p != null && !p.gameObject.scene.IsValid() &&
        p.gameObject.activeSelf && !p.isKinematic;
    private static bool Valida(Variante v) => v != null && PrefabValido(v.prefab) && v.masaKg > 0f;

    /// <summary>
    /// Comprueba el modo autónomo, la escena y los recursos que requiere cada caso del intervalo
    /// elegido.
    /// </summary>
    private string Validar(int primero, int ultimo)
    {
        if (primero < 1 || ultimo > 9 || primero > ultimo) return "Revisa Caso inicial y Caso final.";
        if (LectorModbusM100.Actual != null && LectorModbusM100.Actual.UsarPlc)
            return "Desmarca Usar PLC en la escena de pruebas.";
        if (sistema == null || sistema.SistemaIniciado || sistema.Piston == null || sistema.Mesa == null ||
            (grua = sistema.GetComponent<SecuenciaGrua>()) == null ||
            (mesa = sistema.Mesa.GetComponent<MedicionesMesa>()) == null ||
            (brazo = grua.Inspeccion) == null || brazo != sistema.Mesa.GetComponent<SecuenciaInspeccion>() ||
            portapiezas == null || portapiezas.isKinematic || piezaOriginalIzquierda == null ||
            posicionPiezaIzquierda == null || posicionPiezaIzquierda.IsChildOf(piezaOriginalIzquierda.transform))
            return "Revisa Control Sistema, mesa, grúa, bandeja, pieza izquierda y su marca de carga.";
        if (primero <= 5 && ultimo >= 5 && (posicionBandejaC5 == null ||
            posicionBandejaC5.IsChildOf(portapiezas.transform))) return "Asigna una marca fija de bandeja para C5.";
        if (masaBandejaKg <= 0f || retardoNominalPiston <= 0f || segundosSinProgreso <= 0f ||
            contactosPatas == null || contactosPatas.Length == 0 ||
            !Array.TrueForAll(contactosPatas, c => c != null && !c.isTrigger && c.attachedRigidbody == portapiezas) ||
            contactosBanda1 == null || contactosBanda1.Length == 0 ||
            !Array.TrueForAll(contactosBanda1, c => c != null && !c.isTrigger && c.attachedRigidbody != portapiezas) ||
            arrastres == null || arrastres.Length == 0 || !Array.TrueForAll(arrastres, a => a != null && a.velocidad > 0f))
            return "Revisa masas, tiempos, colliders de contacto y arrastres.";
        for (int c = primero; c <= ultimo; c++)
        {
            bool metal = c == 1 || c == 2 || c == 8 || c == 9;
            bool plastico = c == 4 || c == 9 || c == C3;
            bool fuera = c == 6 || c == 9;
            if ((metal && !Valida(metal18)) || (plastico && !Valida(plastico15)) || (fuera && !Valida(alturaFuera)))
                return NombreCaso(c) + ": revisa el prefab de Project y la masa de cada variante empleada.";
            if (c == 7 && (metal18 == null || !(metal18.masaKg > 0f)))
                return "C7: indica en Metal 18 la masa nominal que usa la pieza roja de 18 mm.";
            if ((c == 7 || c == 9) && (!PrefabValido(rojaMetal18) || rojaMetal18 == metal18.prefab ||
                (plastico15 != null && rojaMetal18 == plastico15.prefab) || (alturaFuera != null && rojaMetal18 == alturaFuera.prefab)))
                return NombreCaso(c) + ": asigna en Roja Metal 18 un prefab rojo distinto de las demás variantes.";
            if (c == 9 && !sistema.MontajeDeLoteValido(portapiezas))
                return "C9 requiere en Control Sistema el mismo portapiezas y las dos marcas fijas de recarga.";
            if (grua.Regla == null) return "Falta la regla de almacenes.";
            var regla = grua.Regla.Copiar();
            regla.ConfigurarCasoDePrueba(ReglaDe(c));
            if (c == C3 && !ParametrosC3(regla, mesa.SensorDeAltura))
                return "C3 · S2 · Altura | Revisá los patrones 1.100 y 1.205, margen 0.010 y límites de admisión 1.100 a 1.208 en la escena guardada.";
            if (c == C3 && ((metal18 != null && plastico15.prefab == metal18.prefab) ||
                (alturaFuera != null && plastico15.prefab == alturaFuera.prefab) || plastico15.prefab == rojaMetal18))
                return "C3: Plastico 15 debe tener un prefab propio.";
            string error = regla.Validar();
            if (!string.IsNullOrEmpty(error)) return NombreCaso(c) + ": " + error;
        }
        return null;
    }

    private static Criterio ReglaDe(int c) =>
        (c == 2 || c == C3) ? Criterio.Altura : c == 7 ? Criterio.Color : Criterio.Material;

    // Se reproducen las semillas históricas de C1, C2 y C4 a C9.
    // El nuevo C3 utiliza el bloque siguiente. El diagnóstico se mantiene separado.
    /// <summary>
    /// Asigna bloques de semillas estables para que la numeración del informe sea compatible con
    /// las series históricas.
    /// </summary>
    private static int BloqueDe(int c) => c == C3 ? 8 : (c < C3 ? c - 1 : c - 2);

    /// <summary>
    /// Mantiene el ejecutor al recargar la escena y crea los archivos de corridas, piezas y, cuando
    /// corresponde, altura.
    /// </summary>
    private IEnumerator Campana(int escena, int primero, int ultimo, int cantidad, int baseSeed, bool piloto = false)
    {
        if (cantidad < 1 || cantidad > 45 || baseSeed < 0 || baseSeed > int.MaxValue - 405)
        {
            Debug.LogError("Revisa la cantidad (1 a 45) y la semilla base (0 a 2147483242).");
            Destroy(gameObject);
            yield break;
        }
        bool incluyeC3 = primero <= C3 && ultimo >= C3;
        string prefijo = primero != C3 || ultimo != C3 ? "MonteCarlo_" :
            (piloto ? "MonteCarlo_C3_Piloto_" : "MonteCarlo_C3_Serie_");
        string raiz = Path.Combine(Application.persistentDataPath, prefijo + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff"));
        string resumen = raiz + "_corridas.csv", detalle = raiz + "_piezas.csv";
        File.WriteAllText(resumen, "caso,corrida,semilla,resultado,motivo,plan,piezas_introducidas,secuencia_observada,depositos_1,depositos_2,masa_bandeja_kg,mu_d,mu_s,factor_bandas,retardo_piston_s,rechazo_medido\n");
        File.WriteAllText(detalle, "caso,corrida,semilla,posicion,entrada,resultado_paso,motivo,etapas,masa_pieza_kg,dx_mm,dz_mm,com_x_pct,com_y_pct,com_z_pct,delta_com_x_u,delta_com_y_u,delta_com_z_u,material,altura_unity,color,s5_leido,brillo,s6_presencia,almacen_asignado,depositos_1,depositos_2,retiro_aplicado,perdida_por_transito,transito_desde_retiro_s,rechazo_medido\n");
        if (incluyeC3)
        {
            File.WriteAllText(raiz + "_altura.csv",
                "caso,tipo_ensayo,corrida,semilla,prefab,criterio,patron15,patron18,tolerancia,min_s2,max_s2,altura_unity,admitida_s2,categoria,almacen,incremento_1,incremento_2,retorno,resultado,motivo\n");
            Debug.Log("C3 | " + raiz + "_altura.csv");
        }
        Debug.Log("Monte Carlo | " + resumen + "\n" + detalle);
        for (int c = primero; c <= ultimo; c++)
        {
            int aprobadas = 0;
            for (int n = 1; n <= cantidad; n++)
            {
                yield return SceneManager.LoadSceneAsync(escena);
                yield return null;
                var montajes = Array.FindAll(FindObjectsOfType<PruebasMonteCarlo>(),
                    m => m.gameObject.scene.buildIndex == escena);
                string error = montajes.Length == 1 ? montajes[0].Validar(c, c) : "Deja un único componente de pruebas activo en la escena.";
                if (error != null)
                {
                    Debug.LogError("Campaña interrumpida. " + error);
                    Destroy(gameObject);
                    yield break;
                }
                var montaje = montajes[0];
                if (c == C3)
                {
                    montaje.rutaAltura = raiz + "_altura.csv";
                    montaje.esPiloto = piloto;
                }
                yield return montaje.Simular(c, n, baseSeed + (piloto ? 405 : BloqueDe(c) * 45 + n - 1), resumen, detalle);
                if (montaje.resultado) aprobadas++;
            }
            Debug.Log(NombreCaso(c) + " terminado | " + aprobadas + "/" + cantidad + " corridas aprobadas");
        }
        yield return SceneManager.LoadSceneAsync(escena);
        Debug.Log("Monte Carlo finalizado | " + resumen);
        Destroy(gameObject);
    }

    private static Tipo TipoParaCaso(int c, System.Random r)
    {
        switch (c)
        {
            case 1:
            case 2:
            case 8: return Tipo.Metal18;
            case C3:
            case 4: return Tipo.Plastico15;
            case 5: return Tipo.Vacio;
            case 6: return Tipo.Fuera19;
            case 7: return Tipo.Roja18;
            case 9: return variantesC9[r.Next(variantesC9.Length)];
            default: throw new ArgumentOutOfRangeException(nameof(c));
        }
    }

    private Pieza PrepararPieza(Tipo tipo, System.Random r)
    {
        var p = new Pieza { tipo = tipo };
        if (tipo == Tipo.Vacio) return p;
        Variante v = tipo == Tipo.Plastico15 ? plastico15 : tipo == Tipo.Fuera19 ? alturaFuera : metal18;
        p.prefab = tipo == Tipo.Roja18 ? rojaMetal18 : v.prefab;
        float radio = Uniforme(r, 2f, 5f), angulo = Uniforme(r, 0f, 2f * Mathf.PI);
        p.dx = radio * Mathf.Cos(angulo);
        p.dz = radio * Mathf.Sin(angulo);
        p.com = new Vector3(Uniforme(r, -2f, 2f), Uniforme(r, -2f, 2f), Uniforme(r, -2f, 2f));
        p.masa = v.masaKg * Uniforme(r, .97f, 1.03f);
        return p;
    }

    /// <summary>
    /// Aplica los parámetros sorteados, sigue el ciclo y escribe el desenlace observado antes de
    /// descargar la escena.
    /// </summary>
    private IEnumerator Simular(int c, int n, int semillaCorrida, string resumen, string detalle)
    {
        caso = c; corrida = n; seed = semillaCorrida; rutaDetalle = detalle;
        var azar = new System.Random(seed);
        masaBandeja = masaBandejaKg * Uniforme(azar, .97f, 1.03f);
        factorVelocidad = Uniforme(azar, .85f, 1.15f);
        retardo = retardoNominalPiston * Uniforme(azar, .85f, 1.15f);
        dinamica = Uniforme(azar, .20f, .45f);
        estatica = Uniforme(azar, Mathf.Max(.25f, dinamica), .55f);
        plan = new Pieza[c == 9 ? 3 : 1];
        for (int i = 0; i < plan.Length; i++) plan[i] = PrepararPieza(TipoParaCaso(c, azar), azar);
        piezaOriginalIzquierda.gameObject.SetActive(false);
        portapiezas.mass = masaBandeja;
        if (c == 5)
        {
            portapiezas.position = posicionBandejaC5.position;
            portapiezas.rotation = posicionBandejaC5.rotation;
        }
        foreach (var a in arrastres) a.velocidad *= factorVelocidad;
        sistema.Piston.RetardoPrueba = retardo;
        var contacto = new PhysicMaterial("Contacto Monte Carlo") {
            dynamicFriction = dinamica, staticFriction = estatica, bounciness = 0f,
            frictionCombine = PhysicMaterialCombine.Maximum, bounceCombine = PhysicMaterialCombine.Minimum };
        foreach (var p in contactosPatas) p.sharedMaterial = contacto;
        foreach (var b in contactosBanda1) b.sharedMaterial = contacto;
        grua.Regla.ConfigurarCasoDePrueba(ReglaDe(c));
        inicial1 = grua.Total1; inicial2 = grua.Total2; ciclosBase = sistema.CiclosCompletados;
        if (c == 9)
        {
            sistema.PrepararLoteDePrueba(new[] { plan[1].prefab, plan[2].prefab });
            sistema.AntesDeRecargar += VerificarAntesDeRecarga;
            sistema.PiezaRecargada += AlRecargar;
        }
        else sistema.DesactivarRecargaParaPrueba();
        if (c == 8) brazo.TransitoIniciado += RetirarDeBanda;
        Rigidbody primera = Actual.prefab == null ? null :
            Instantiate(Actual.prefab, posicionPiezaIzquierda.position, posicionPiezaIzquierda.rotation);
        RegistrarEntrada(primera, Actual.prefab);
        Physics.SyncTransforms();
        yield return new WaitForFixedUpdate();
        yield return null;
        grua.IniciarSistemaConfigurado();
        if (!sistema.SistemaIniciado) Finalizar(false, "Inicio rechazado. " + (sistema.AvisoInicio ?? grua.AlertaOperador));
        while (!terminado)
        {
            Observar();
            if (!string.IsNullOrEmpty(AlertaActual()))
            {
                // Dar tiempo a que el control general propague la alerta y apague los actuadores.
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Observar();
                EvaluarAlerta();
            }
            else if (!sistema.SistemaIniciado) Finalizar(false, "La secuencia se detuvo sin confirmar el resultado.");
            else if (grua.CicloTerminado && (c != 9 || (indice == plan.Length - 1 && sistema.EnPausa)))
            {
                bool paso = DepositoCorrecto();
                Finalizar(paso, paso ? "Depósitos y retorno confirmados" : "Depósito, lectura, orden o retorno incorrecto");
            }
            else
            {
                float limite = segundosSinProgreso;
                if (brazo.EnTransitoDeBanda)
                    limite = Mathf.Max(limite, brazo.TiempoMaximoDeTransito + 1f);
                if (Time.time - Actual.progreso >= limite) Finalizar(false, "Sin progreso en " + Actual.ultimaEtapa);
            }
            if (!terminado) yield return null;
        }
        EscribirPieza(resultado, motivo);
        int d1 = grua.Total1 - inicial1, d2 = grua.Total2 - inicial2;
        // El plan completo se conserva aunque S2 o S3 detengan el lote.
        string[] etiquetas = Array.ConvertAll(plan, p => p.tipo.ToString());
        Fila(resumen, NombreCaso(caso), corrida, seed, resultado ? 1 : 0, motivo, string.Join(" > ", etiquetas),
            caso == 5 ? 0 : visitadas, string.Join(" > ", Array.ConvertAll(plan, p => p.entrada), 0, visitadas), d1, d2, masaBandeja, dinamica, estatica, factorVelocidad, retardo, RechazoMedido);
        sistema.AntesDeRecargar -= VerificarAntesDeRecarga;
        sistema.PiezaRecargada -= AlRecargar;
        brazo.TransitoIniciado -= RetirarDeBanda;
        if (caso == C3) EscribirAltura();
        sistema.TerminarPruebaLocal();
        Destroy(contacto);
    }

    private string rutaAltura;
    private bool esPiloto;
    private void EscribirAltura()
    {
        var regla = grua.Regla;
        var sensor = mesa.SensorDeAltura;
        Fila(rutaAltura, NombreCaso(caso), esPiloto ? "Piloto" : "Serie", corrida, seed,
            Actual.prefab.name, regla.CriterioActual, regla.Patron15, regla.Patron18, regla.Tolerancia,
            sensor.alturaMinima, sensor.alturaMaxima,
            mesa.AlturaLeida ? mesa.AlturaUnidadesUnity.ToString("R", CultureInfo.InvariantCulture) : "",
            mesa.AlturaLeida ? (mesa.AlturaFueraDeLimites ? "0" : "1") : "",
            grua.CategoriaAsignada, grua.AlmacenAsignado, grua.Total1 - inicial1, grua.Total2 - inicial2,
            grua.CicloTerminado && grua.Elevacion.EnReposo ? 1 : 0, resultado ? 1 : 0, motivo);
    }

    /// <summary>
    /// Registra la variante introducida y aplica a su cuerpo las perturbaciones de posición, masa y
    /// centro de masa.
    /// </summary>
    private void RegistrarEntrada(Rigidbody cuerpo, Rigidbody origen)
    {
        Pieza p = Actual;
        p.cuerpo = cuerpo;
        p.base1 = grua.Total1;
        p.base2 = grua.Total2;
        p.progreso = Time.time;
        visitadas++;
        if (origen == null) p.entrada = "Vacio";
        else if (metal18 != null && origen == metal18.prefab) p.entrada = "Metal18";
        else if (plastico15 != null && origen == plastico15.prefab) p.entrada = "Plastico15";
        else if (alturaFuera != null && origen == alturaFuera.prefab) p.entrada = "Fuera19";
        else if (origen == rojaMetal18) p.entrada = "Roja18";
        else p.entrada = origen.name;
        if (origen != p.prefab || (cuerpo == null) != (p.tipo == Tipo.Vacio))
        {
            Finalizar(false, "La recarga no entregó el prefab previsto para esta posición.");
            return;
        }
        if (cuerpo == null) return;
        const float unidadesPorMilimetro = .02536f;
        Vector3 local = new Vector3(p.dx, 0f, p.dz) * unidadesPorMilimetro;
        cuerpo.position += cuerpo.rotation * local;
        cuerpo.mass = p.masa;
        Vector3 centro = cuerpo.centerOfMass;
        Vector3 referencia = centro;
        // Un centro nominal en cero también admite excentricidad. Usar en ese eje
        // la semiextensión de los colliders proyectada sobre el eje del Rigidbody.
        Bounds volumen = new Bounds();
        bool primero = true;
        foreach (Collider c in cuerpo.GetComponentsInChildren<Collider>())
        {
            if (c.isTrigger || !c.enabled || c.attachedRigidbody != cuerpo) continue;
            if (primero) { volumen = c.bounds; primero = false; }
            else volumen.Encapsulate(c.bounds);
        }
        if (Mathf.Approximately(centro.x, 0f)) referencia.x = Proyeccion(volumen.extents, cuerpo.transform.right);
        if (Mathf.Approximately(centro.y, 0f)) referencia.y = Proyeccion(volumen.extents, cuerpo.transform.up);
        if (Mathf.Approximately(centro.z, 0f)) referencia.z = Proyeccion(volumen.extents, cuerpo.transform.forward);
        p.desplazamientoCom = Vector3.Scale(referencia, p.com * .01f);
        cuerpo.centerOfMass = centro + p.desplazamientoCom;
    }

    private static float Proyeccion(Vector3 semiejes, Vector3 direccion) =>
        semiejes.x * Mathf.Abs(direccion.x) + semiejes.y * Mathf.Abs(direccion.y) + semiejes.z * Mathf.Abs(direccion.z);

    private void VerificarAntesDeRecarga()
    {
        Observar();
        if (terminado || indice >= plan.Length - 1 || !DepositoCorrecto() ||
            sistema.CiclosCompletados - ciclosBase != indice + 1 || !brazo.PuedeRearmar ||
            (Actual.cuerpo != null && Actual.cuerpo.gameObject.activeInHierarchy))
        {
            Finalizar(false, "Recarga sin confirmar pieza anterior retirada, lecturas, destino, retorno y ciclo terminado.");
            sistema.SolicitarPausa(true);
            return;
        }
        EscribirPieza(true, "Depósito único y retorno antes de la recarga");
    }

    private void AlRecargar(Rigidbody origen, Rigidbody nueva)
    {
        indice++;
        RegistrarEntrada(nueva, origen);
        // Fin del lote finito. Las transiciones anteriores las ordena ControlSecuencia.
        if (indice == plan.Length - 1 || terminado) sistema.SolicitarPausa(true);
    }

    /// <summary>
    /// En C8 retira únicamente la pieza del ciclo después de confirmar el apoyo y la salida libre.
    /// </summary>
    private void RetirarDeBanda(Rigidbody cuerpo)
    {
        if (Actual.retiro) return;
        if (cuerpo == null || cuerpo != Actual.cuerpo || !brazo.PiezaApoyadaEnBanda || !brazo.ConfirmarHazDeSalidaLibre())
        {
            Finalizar(false, "C8: no se confirmó la pieza del ciclo apoyada en la banda con el haz de salida libre.");
            return;
        }
        Actual.inicioRetiro = Time.time;
        Actual.retiro = true;
        cuerpo.gameObject.SetActive(false);
        Physics.SyncTransforms();
    }

    /// <summary>
    /// Comprueba el orden de las estaciones y registra las transiciones internas para detectar
    /// falta de progreso.
    /// </summary>
    private void Observar()
    {
        Pieza p = Actual;
        EtapaMesa etapa = sistema.Mesa.EtapaActual;
        int estacion;
        switch (etapa)
        {
            case EtapaMesa.Sensor2: estacion = 1; break;
            case EtapaMesa.Sensor3: estacion = 2; break;
            case EtapaMesa.Sensor4: estacion = 3; break;
            case EtapaMesa.Sensor5: estacion = 4; break;
            case EtapaMesa.Sensor6: estacion = 5; break;
            default: estacion = 0; break;
        }
        if (estacion > p.estaciones)
        {
            if (estacion != p.estaciones + 1) p.ordenCorrecto = false;
            p.estaciones = estacion;
        }
        else if (estacion != 0 && estacion < p.estaciones) p.ordenCorrecto = false;
        if (mesa.PiezaDelCiclo != null && mesa.PiezaDelCiclo != p.cuerpo) p.identidadIncorrecta = true;
        if (brazo.PiezaDelCiclo != null && brazo.PiezaDelCiclo != p.cuerpo) p.identidadIncorrecta = true;
        p.accionGrua |= brazo.GestionadaPorGrua || grua.PiezaDelCiclo != null ||
            (grua.Etapa != SecuenciaGrua.EstadoGrua.EsperandoPieza && grua.Etapa != SecuenciaGrua.EstadoGrua.Alerta);
        string etapaActual = sistema.Etapa + "/" + etapa + "/" + brazo.Etapa + "/" + grua.EtapaVisible;
        if (etapaActual == p.ultimaEtapa) return;
        p.etapas += (p.ultimaEtapa == null ? "" : " > ") + etapaActual;
        p.ultimaEtapa = etapaActual;
        p.progreso = Time.time;
    }

    private bool ConteoLoteCorrecto(int piezasDepositadas)
    {
        int metal = 0, plastico = 0;
        for (int i = 0; i < piezasDepositadas; i++)
        {
            if (plan[i].tipo == Tipo.Metal18) metal++;
            else if (plan[i].tipo == Tipo.Plastico15) plastico++;
            else return false;
        }
        return grua.Total1 - inicial1 == metal && grua.Total2 - inicial2 == plastico;
    }

    /// <summary>
    /// Verifica identidad, lecturas, almacén, incremento de contadores y retorno para una entrega
    /// aceptada.
    /// </summary>
    private bool DepositoCorrecto()
    {
        Pieza p = Actual;
        if (caso == 5 || caso == 6 || caso == 7 || caso == 8 || p.tipo == Tipo.Fuera19 || p.tipo == Tipo.Roja18 ||
            p.identidadIncorrecta || !p.ordenCorrecto || p.estaciones != 5 ||
            !grua.CicloTerminado || !grua.Elevacion.EnReposo || !mesa.AlturaLeida ||
            !mesa.PresenciaFinal || (exigirLecturaS5 && !mesa.BrilloLeido)) return false;
        if (caso == 9 && (!ConteoLoteCorrecto(indice + 1) ||
            sistema.CiclosCompletados - ciclosBase != indice + 1)) return false;
        bool plastica = p.tipo == Tipo.Plastico15;
        if (mesa.MaterialMedido != (plastica ? MaterialPieza.Plastica : MaterialPieza.Metalica)) return false;
        ColorPieza esperado = plastica ? ColorPieza.Negro : ColorPieza.Blanco;
        if (mesa.ColorMedido == ColorPieza.Desconocido || (caso == 9 && mesa.ColorMedido != esperado)) return false;
        if (caso == 2 && Mathf.Abs(mesa.AlturaUnidadesUnity - grua.Regla.Patron18) > grua.Regla.Tolerancia) return false;
        if (caso == C3)
        {
            float h = mesa.AlturaUnidadesUnity;
            if (!plastica || p.entrada != "Plastico15" || mesa.ColorMedido != ColorPieza.Negro ||
                mesa.AlturaFueraDeLimites || !ParametrosC3(grua.Regla, mesa.SensorDeAltura) ||
                !(h >= 1.100f && h <= 1.110f) ||
                Mathf.Abs(h - grua.Regla.Patron15) > grua.Regla.Tolerancia ||
                grua.CategoriaAsignada != ConfiguracionClasificacion.Categoria.Altura15mm)
                return false;
        }
        bool almacen1 = caso == C3 || (!plastica && caso != 2);
        return grua.AlmacenAsignado == (almacen1 ? Almacen.Almacen1 : Almacen.Almacen2) &&
            grua.Total1 - p.base1 == (almacen1 ? 1 : 0) && grua.Total2 - p.base2 == (almacen1 ? 0 : 1);
    }

    private string AlertaActual()
    {
        if (!string.IsNullOrEmpty(sistema.Alerta)) return sistema.Alerta;
        if (!string.IsNullOrEmpty(brazo.Alerta)) return brazo.Alerta;
        if (!string.IsNullOrEmpty(mesa.Alerta)) return mesa.Alerta;
        return grua.AlertaOperador;
    }

    /// <summary>
    /// Contrasta la parada observada con el caso esperado, la etapa alcanzada y los contadores de
    /// depósito.
    /// </summary>
    private void EvaluarAlerta()
    {
        Pieza p = Actual;
        string alerta = AlertaActual() ?? "";
        bool detenida = !string.IsNullOrEmpty(sistema.Alerta) && !sistema.Banda.encendido &&
            brazo.BandaPiezasDetenida && !sistema.Mesa.encendido && !p.accionGrua && grua.Elevacion.EnReposo;
        bool valida = detenida && !p.identidadIncorrecta && p.ordenCorrecto &&
            grua.Total1 == p.base1 && grua.Total2 == p.base2;
        if (caso == 9)
            valida &= ConteoLoteCorrecto(indice) && sistema.CiclosCompletados - ciclosBase == indice;
        if (caso == 5)
            valida &= p.estaciones == 0 && grua.AlmacenAsignado == Almacen.SinAsignar &&
                mesa.PiezaDelCiclo == null && mesa.MaterialMedido == MaterialPieza.SinLectura &&
                alerta.Contains("No se detectó una pieza debajo de la ventosa");
        else if (caso == 6 || (caso == 9 && p.tipo == Tipo.Fuera19))
            valida &= grua.AlmacenAsignado == Almacen.SinAsignar && p.estaciones == 2 &&
                mesa.AlturaLeida && mesa.AlturaFueraDeLimites && mesa.PiezaDelCiclo == p.cuerpo &&
                (caso != 9 || (mesa.MaterialMedido == MaterialPieza.Plastica && mesa.SensorDeAltura != null &&
                    mesa.AlturaUnidadesUnity > mesa.SensorDeAltura.alturaMaxima));
        else if ((caso == 7 || caso == 9) && p.tipo == Tipo.Roja18)
            valida &= grua.AlmacenAsignado == Almacen.SinAsignar && p.estaciones == 3 &&
                p.cuerpo != null && mesa.PiezaDelCiclo == p.cuerpo && mesa.MaterialMedido == MaterialPieza.Metalica &&
                mesa.AlturaLeida && !mesa.AlturaFueraDeLimites && mesa.ColorFueraDeAdmision &&
                !string.IsNullOrEmpty(mesa.Alerta) && !mesa.BrilloLeido && !mesa.PresenciaFinal;
        else if (caso == 8)
            valida &= p.retiro && brazo.PerdidaPorTiempoDeTransito && p.estaciones == 5 && mesa.PresenciaFinal &&
                mesa.AlturaLeida && !mesa.AlturaFueraDeLimites && mesa.MaterialMedido == MaterialPieza.Metalica &&
                mesa.ColorMedido == ColorPieza.Blanco && (!exigirLecturaS5 || mesa.BrilloLeido) &&
                brazo.InstantePerdida - p.inicioRetiro + .001f >= brazo.TiempoMaximoDeTransito;
        else valida = false;
        Finalizar(valida, alerta.Length > 0 ? alerta : "No se mantuvo la alerta.");
    }

    private void Finalizar(bool bien, string mensaje)
    {
        if (terminado) return;
        terminado = true; resultado = bien; motivo = mensaje;
    }

    /// <summary>
    /// Registra el detalle y los incrementos de esta pieza, que en C9 se acumulan para obtener el
    /// total del lote.
    /// </summary>
    private void EscribirPieza(bool bien, string mensaje)
    {
        Pieza p = Actual;
        if (p.registrada) return;
        p.registrada = true;
        Fila(rutaDetalle, NombreCaso(caso), corrida, seed, indice + 1, p.entrada, bien ? 1 : 0, mensaje, p.etapas,
            p.masa, p.dx, p.dz, p.com.x, p.com.y, p.com.z, p.desplazamientoCom.x, p.desplazamientoCom.y, p.desplazamientoCom.z, mesa.MaterialMedido,
            mesa.AlturaLeida ? (object)mesa.AlturaUnidadesUnity : "", mesa.ColorMedido, mesa.BrilloLeido,
            mesa.BrilloLeido ? (object)mesa.BrilloMedido : "", mesa.PresenciaFinal, grua.AlmacenAsignado,
            grua.Total1 - p.base1, grua.Total2 - p.base2, p.retiro, brazo.PerdidaPorTiempoDeTransito,
            p.retiro && brazo.PerdidaPorTiempoDeTransito ? (object)(brazo.InstantePerdida - p.inicioRetiro) : "", RechazoMedido);
    }

    private static float Uniforme(System.Random r, float min, float max) => min + (max - min) * (float)r.NextDouble();
    private static void Fila(string ruta, params object[] valores)
    {
        string[] campos = Array.ConvertAll(valores, v => "\"" +
            Convert.ToString(v, CultureInfo.InvariantCulture).Replace("\"", "\"\"") + "\"");
        File.AppendAllText(ruta, string.Join(",", campos) + Environment.NewLine);
    }
}
