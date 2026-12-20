using UnityEngine;

/// <summary>
/// Especializa la detección de apoyo para la cinta que recibe la pieza desde la ventosa.
/// </summary>
/// <remarks>
/// Asignar la superficie de contacto al objeto propietario del Rigidbody de la banda. Hereda el
/// filtro de ApoyoPieza y exige un Rigidbody asociado. Verificar el apoyo después de liberar la
/// pieza.
/// </remarks>
[DisallowMultipleComponent]
public class SensorApoyoBanda : ApoyoPieza
{
    protected override bool RequiereRigidbody => true;
}
