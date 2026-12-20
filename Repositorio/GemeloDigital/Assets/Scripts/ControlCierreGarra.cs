using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Coordina los cuatro dedos de la garra y verifica el contacto con la pieza objetivo.
/// </summary>
/// <remarks>
/// Asignar los cuatro ContactoGrip y sus cuerpos en GarraVer. Ajustar velocidad y tiempo máximo de
/// cierre. La confirmación exige cuatro contactos sobre la pieza prevista. Consultar FalloCierre si
/// vence el tiempo de cierre.
/// </remarks>
public class ControlCierreGarra : MonoBehaviour
{
    [Header("Contactos")]
    public ContactoGrip grip01;
    public ContactoGrip grip02;
    public ContactoGrip grip03;
    public ContactoGrip grip04;

    [Header("Pieza")]
    public Rigidbody piezaObjetivo;

    [Header("Orden")]
    public bool cerrar;

    [Header("Movimiento")]
    [Min(0.001f)]
    public float velocidad = 0.01f;

    [Header("Tiempo maximo para conseguir el agarre")]
    [Min(0.1f)]
    public float tiempoMaximoCierre = 15f;

    [Header("Estado")]
    [SerializeField] private bool cuatroEnContacto;
    [SerializeField] private bool abierta;
    [SerializeField] private bool falloCierre;
    [SerializeField] private float tiempoCerrando;

    public bool CuatroEnContacto => cuatroEnContacto;
    public bool Abierta => abierta;
    public bool FalloCierre => falloCierre;
    private bool inicializado;
    public bool Configurado
    {
        get
        {
            if (!inicializado)
                return false;
            for (int i = 0; i < 4; i++)
            {
                if (sensores[i] == null || !sensores[i].isActiveAndEnabled ||
                    sensores[i].capasPiezas.value == 0 || cuerpos[i] == null ||
                    !cuerpos[i].isKinematic || cuerpos[i].transform.parent != transform)
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Registra una pieza dinámica con la garra abierta y restablece las banderas del cierre
    /// anterior.
    /// </summary>
    public bool PrepararPieza(Rigidbody pieza)
    {
        if (!isActiveAndEnabled || !Configurado || !Abierta ||
            pieza == null || pieza.isKinematic)
            return false;
        piezaObjetivo = pieza;
        cerrar = false;
        agarreConfirmado = false;
        cuatroEnContacto = false;
        falloCierre = false;
        tiempoCerrando = 0f;
        return true;
    }

    /// <summary>
    /// Comprueba en los cuatro dedos la identidad de la misma pieza durante este instante.
    /// </summary>
    public bool CuatroContactosActuales(Rigidbody pieza)
    {
        if (!Configurado || pieza == null)
            return false;
        for (int i = 0; i < 4; i++)
        {
            if (!sensores[i].EstaTocando(pieza))
                return false;
        }
        return true;
    }

    private ContactoGrip[] sensores;
    private Rigidbody[] cuerpos;
    private Vector3[] posicionesAbiertas;

    // Al confirmar el agarre, mantiene la posicion alcanzada
    // hasta recibir una orden de apertura.
    private bool agarreConfirmado;

    private void Start()
    {
        sensores = new[] { grip01, grip02, grip03, grip04 };
        cuerpos = new Rigidbody[4];
        posicionesAbiertas = new Vector3[4];

        for (int i = 0; i < 4; i++)
        {
            if (sensores[i] == null)
            {
                Fallar("Falta asignar uno de los cuatro Grip.");
                return;
            }

            cuerpos[i] = sensores[i].GetComponent<Rigidbody>();

            if (cuerpos[i] == null ||
                !cuerpos[i].isKinematic ||
                cuerpos[i].transform.parent != transform)
            {
                Fallar(
                    "Coloca este script en GarraVer. Cada Grip debe " +
                    "ser hijo directo suyo y tener Rigidbody cinematico."
                );
                return;
            }

            posicionesAbiertas[i] =
                cuerpos[i].transform.localPosition;
        }

        posicionesAbiertas[0].x = -0.05f;
        posicionesAbiertas[1].y = 0.05f;
        posicionesAbiertas[2].x = 0.05f;
        posicionesAbiertas[3].y = -0.05f;
        inicializado = true;
    }

    private void FixedUpdate()
    {
        float paso =
            Mathf.Max(0f, velocidad) * Time.fixedDeltaTime;

        if (!cerrar)
        {
            agarreConfirmado = false;
            cuatroEnContacto = false;
            falloCierre = false;
            tiempoCerrando = 0f;

            AbrirGrips(paso);
            return;
        }

        abierta = false;

        // Una vez conseguido el agarre, no sigue apretando.
        if (agarreConfirmado || falloCierre)
            return;

        if (piezaObjetivo == null)
        {
            if (ControlSecuencia.EnAutomatico)
                DetenerPorFallo("No hay una pieza objetivo asignada.");
            else
                CerrarEnVacio(paso);
            return;
        }

        bool todosTocan = true;

        for (int i = 0; i < 4; i++)
        {
            todosTocan &=
                sensores[i].EstaTocando(piezaObjetivo);
        }

        if (todosTocan)
        {
            cuatroEnContacto = true;
            agarreConfirmado = true;

            Debug.Log(
                "Los cuatro Grip tocaron la pieza. Cierre terminado.",
                this
            );

            return;
        }

        tiempoCerrando += Time.fixedDeltaTime;

        if (tiempoCerrando >= tiempoMaximoCierre)
        {
            DetenerPorFallo(
                "No se consiguieron los cuatro contactos dentro " +
                "del tiempo maximo. Abre la garra y revisa la pieza."
            );
            return;
        }

        // Todos avanzan la misma distancia.
        // Un contacto individual no detiene el movimiento.
        for (int i = 0; i < 4; i++)
        {
            Transform padre = cuerpos[i].transform.parent;

            Vector3 siguiente =
                padre.InverseTransformPoint(cuerpos[i].position);

            switch (i)
            {
                case 0: siguiente.x += paso; break;
                case 1: siguiente.y -= paso; break;
                case 2: siguiente.x -= paso; break;
                case 3: siguiente.y += paso; break;
            }

            cuerpos[i].MovePosition(
                padre.TransformPoint(siguiente)
            );
        }
    }

    private void CerrarEnVacio(float paso)
    {
        // En una prueba individual la pinza puede cerrar sin inventar un agarre.
        for (int i = 0; i < cuerpos.Length; i++)
        {
            if (sensores[i].EnContacto) continue;
            Transform padre = cuerpos[i].transform.parent;
            Vector3 local = padre.InverseTransformPoint(cuerpos[i].position);
            if (i == 0 || i == 2) local.x = Mathf.MoveTowards(local.x, 0f, paso);
            else local.y = Mathf.MoveTowards(local.y, 0f, paso);
            cuerpos[i].MovePosition(padre.TransformPoint(local));
        }
    }

    private void AbrirGrips(float paso)
    {
        bool todosAbiertos = true;

        for (int i = 0; i < 4; i++)
        {
            Transform padre = cuerpos[i].transform.parent;

            Vector3 actual =
                padre.InverseTransformPoint(cuerpos[i].position);

            Vector3 destino = posicionesAbiertas[i];

            todosAbiertos &=
                Vector3.Distance(actual, destino) <= 0.0001f;

            Vector3 siguiente =
                Vector3.MoveTowards(actual, destino, paso);

            cuerpos[i].MovePosition(
                padre.TransformPoint(siguiente)
            );
        }

        abierta = todosAbiertos;
    }

    /// <summary>
    /// Activa la orden de cierre del conjunto de dedos.
    /// </summary>
    public void Cerrar()
    {
        cerrar = true;
    }

    /// <summary>
    /// Retira la orden de cierre y permite que los dedos recuperen las posiciones abiertas.
    /// </summary>
    public void Abrir()
    {
        cerrar = false;
    }

    private void DetenerPorFallo(string mensaje)
    {
        falloCierre = true;
        cuatroEnContacto = false;
        Debug.LogWarning(mensaje, this);
    }

    private void Fallar(string mensaje)
    {
        Debug.LogError(mensaje, this);
        enabled = false;
    }
}
