using UnityEngine;

/// <summary>
/// Proporciona la representación común de los haces y la indicación de ocupación visible.
/// </summary>
/// <remarks>
/// Las clases derivadas definen la marca, el estado local y, si corresponde, la polaridad. Asignar
/// salidaHaz y llegadaHaz. InterrumpidoVisible combina la ocupación local con la lectura del PLC
/// mediante OR. Para contrastar fuentes deben consultarse las señales independientes.
/// </remarks>
public abstract class HazEstacion : MonoBehaviour
{
    public Transform salidaHaz;
    public Transform llegadaHaz;
    [SerializeField] protected bool activoEnCero;
    [SerializeField, Min(0.0001f)] private float grosorHaz = 0.003f;
    [Tooltip("Opcional. Material que admite color de vértice para mostrar la línea en Game.")]
    [SerializeField] private Material materialHaz;
    protected abstract int BitHaz { get; }
    protected virtual bool NivelBajo => activoEnCero;
    protected abstract bool OcupacionLocal { get; }
    public bool InterrumpidoVisible => OcupacionLocal || LectorModbusM100.Detecta(BitHaz, NivelBajo);
    private LineRenderer linea;
    private Material materialCreado;

    protected virtual void LateUpdate()
    {
        if (salidaHaz == null || llegadaHaz == null)
        {
            if (linea != null) linea.enabled = false;
            return;
        }
        if (linea == null)
        {
            var hijo = new GameObject("Haz");
            hijo.layer = gameObject.layer;
            hijo.transform.SetParent(transform, false);
            linea = hijo.AddComponent<LineRenderer>();
            linea.useWorldSpace = true;
            linea.positionCount = 2;
            linea.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            linea.receiveShadows = false;
            if (materialHaz != null) linea.sharedMaterial = materialHaz;
            else
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    materialCreado = new Material(shader);
                    linea.sharedMaterial = materialCreado;
                }
            }
        }
        linea.enabled = true;
        linea.startWidth = linea.endWidth = grosorHaz;
        linea.startColor = linea.endColor = InterrumpidoVisible ? Color.red : Color.green;
        linea.SetPosition(0, salidaHaz.position);
        linea.SetPosition(1, llegadaHaz.position);
    }

    protected virtual void OnDrawGizmos()
    {
        if (salidaHaz == null || llegadaHaz == null) return;
        Color anterior = Gizmos.color;
        Gizmos.color = InterrumpidoVisible ? Color.red : Color.green;
        Gizmos.DrawLine(salidaHaz.position, llegadaHaz.position);
        Gizmos.color = anterior;
    }

    protected virtual void OnDisable()
    {
        if (linea != null) linea.enabled = false;
    }

    protected virtual void OnDestroy()
    {
        if (linea != null) Destroy(linea.gameObject);
        if (materialCreado != null) Destroy(materialCreado);
    }
}

