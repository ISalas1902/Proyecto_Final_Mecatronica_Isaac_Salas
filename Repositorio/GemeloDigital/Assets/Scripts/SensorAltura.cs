using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class SensorAltura : MonoBehaviour
{
    [Header("Referencias")]
    public Transform origenMedicion;
    public Transform referenciaSuperficie;
    public MovimientoDesplazador desplazador;
    public LayerMask capasPiezas;

    [Header("Configuracion de prueba")]
    [Min(0.01f)]
    public float alcanceMaximo = 10f;

    public float alturaMinima = 0.5f;
    public float alturaMaxima = 2f;

    [Header("Orden manual")]
    public bool medir;

    [Header("Ultimo resultado - unidades Unity")]
    [SerializeField] private bool medicionRealizada;
    [SerializeField] private bool medicionValida;
    [SerializeField] private bool piezaValida;
    [SerializeField] private float alturaMedida;
    [SerializeField] private float distanciaMedida;
    [SerializeField] private string piezaMedida;

    public Rigidbody CuerpoMedido { get; private set; }

    public bool MedicionRealizada => medicionRealizada;
    public bool MedicionValida => medicionValida;
    public bool PiezaValida => piezaValida;
    public float AlturaMedida => alturaMedida;

    private bool fcExtendidoAnterior, medidaFisicaPendiente;
    public string MedidaVisible => MedicionValida ? Formatear(alturaMedida) : "Sin medida";
    public static string Formatear(float lectura)
    {
        var control = ControlSecuencia.Actual;
        var grua = control != null ? control.GetComponent<SecuenciaGrua>() : null;
        if (grua != null && grua.Regla != null && grua.Regla.EnMilimetros(lectura, out float mm))
            return mm.ToString("0.0") + " mm";
        return lectura.ToString("0.000") + " unidades Unity";
    }

    private void OnEnable()
    {
        fcExtendidoAnterior = medidaFisicaPendiente = false;
        LimpiarResultado();
    }

    private void LateUpdate()
    {
        bool fc = LectorModbusM100.Detecta(106);
        if (fc && !fcExtendidoAnterior) medidaFisicaPendiente = true;
        if (!fc) medidaFisicaPendiente = false;
        fcExtendidoAnterior = fc;
        if (!ControlSecuencia.EnAutomatico && medidaFisicaPendiente && desplazador != null && desplazador.EstaExtendido)
        {
            medidaFisicaPendiente = false;
            medir = true;
        }
        if (!medir)
            return;

        medir = false;
        Medir();
    }

    public void Medir()
    {
        LimpiarResultado();

        if (origenMedicion == null ||
            referenciaSuperficie == null ||
            desplazador == null ||
            capasPiezas.value == 0)
        {
            Debug.LogWarning(
                "Faltan referencias o la capa de las piezas.",
                this
            );
            return;
        }

        if (!desplazador.EstaExtendido)
        {
            Debug.LogWarning(
                "Extiende completamente el desplazador antes de medir.",
                this
            );
            return;
        }

        if (alturaMinima < 0f || alturaMaxima < alturaMinima)
        {
            Debug.LogWarning("Revisa los limites de altura.", this);
            return;
        }

        medicionRealizada = true;

        // La plataforma es horizontal: medimos hacia abajo
        // en los ejes globales de Unity.
        Vector3 direccion = Vector3.down;

        float distanciaBase = Vector3.Dot(
            referenciaSuperficie.position - origenMedicion.position,
            direccion
        );

        if (distanciaBase <= 0f)
        {
            Debug.LogWarning(
                "El origen debe estar por encima de la superficie.",
                this
            );
            return;
        }

        // Actualizar los colliders que se hayan movido por Transform.
        Physics.SyncTransforms();

        RaycastHit impacto;

        bool detectada = Physics.Raycast(
            origenMedicion.position,
            direccion,
            out impacto,
            Mathf.Min(alcanceMaximo, distanciaBase),
            capasPiezas,
            QueryTriggerInteraction.Ignore
        );

        if (!detectada)
        {
            Debug.Log("Medicion sin pieza detectada.", this);
            return;
        }

        // Evitar aceptar una cara lateral como superficie superior.
        if (Vector3.Dot(impacto.normal, Vector3.up) < 0.8f)
        {
            Debug.Log("La superficie detectada no es suficientemente horizontal.", this);
            return;
        }

        distanciaMedida = impacto.distance;
        alturaMedida = distanciaBase - distanciaMedida;
        piezaMedida = impacto.rigidbody != null
            ? impacto.rigidbody.name
            : impacto.collider.name;

        CuerpoMedido = impacto.rigidbody;
        medicionValida = true;

        piezaValida =
            alturaMedida >= alturaMinima &&
            alturaMedida <= alturaMaxima;

        Debug.Log(
            "Pieza: " + piezaMedida +
            " | Altura: " + alturaMedida.ToString("F3") +
            " unidades Unity | Valida: " + piezaValida,
            this
        );
    }

    public void LimpiarResultado()
    {
        CuerpoMedido = null;
        medicionRealizada = false;
        medicionValida = false;
        piezaValida = false;
        alturaMedida = 0f;
        distanciaMedida = 0f;
        piezaMedida = "";
    }

    private void OnDrawGizmosSelected()
    {
        if (origenMedicion == null)
            return;

        Gizmos.color = medicionValida ? Color.green : Color.yellow;

        Gizmos.DrawLine(
            origenMedicion.position,
            origenMedicion.position +
            Vector3.down * Mathf.Max(0f, alcanceMaximo)
        );
    }
}
