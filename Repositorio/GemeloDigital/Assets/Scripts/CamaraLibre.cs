using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Permite recorrer la escena sin intervenir en la secuencia de control.
/// </summary>
/// <remarks>
/// Mantener pulsado el botón derecho del ratón y orientar la vista moviéndolo. Usar W, A, S y D
/// para desplazarse, E y Q para subir o bajar. Mayús izquierda multiplica la velocidad. Si la vista
/// permanece inmóvil, comprobar el foco de Game y los ejes Mouse X y Mouse Y.
/// </remarks>
public class CamaraLibre : MonoBehaviour
{
    public float velocidad = 5f;
    public float sensibilidad = 2f;
    public float multiplicadorRapido = 3f;

    private void Update()
    {
        // Mover y girar únicamente al mantener el botón derecho.
        if (!Input.GetMouseButton(1))
            return;

        float giroHorizontal =
            Input.GetAxis("Mouse X") * sensibilidad;

        float giroVertical =
            Input.GetAxis("Mouse Y") * sensibilidad;

        transform.Rotate(Vector3.up, giroHorizontal, Space.World);
        transform.Rotate(Vector3.right, -giroVertical, Space.Self);

        Vector3 movimiento = Vector3.zero;

        if (Input.GetKey(KeyCode.W)) movimiento += transform.forward;
        if (Input.GetKey(KeyCode.S)) movimiento -= transform.forward;
        if (Input.GetKey(KeyCode.D)) movimiento += transform.right;
        if (Input.GetKey(KeyCode.A)) movimiento -= transform.right;
        if (Input.GetKey(KeyCode.E)) movimiento += Vector3.up;
        if (Input.GetKey(KeyCode.Q)) movimiento -= Vector3.up;

        float rapidez = velocidad;

        if (Input.GetKey(KeyCode.LeftShift))
            rapidez *= multiplicadorRapido;

        transform.position +=
            movimiento.normalized * rapidez * Time.deltaTime;
    }
}
