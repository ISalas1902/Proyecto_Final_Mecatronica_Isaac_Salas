using UnityEngine;

/// <summary>
/// Verifica el contacto de la pieza con la superficie que la recibe en el almacén.
/// </summary>
/// <remarks>
/// Asignar una superficie física virtual distinta para cada almacén y mantener Is Trigger
/// desactivado. Hereda la comprobación de apoyo de ApoyoPieza. SecuenciaGrua combina este resultado
/// con el haz y los límites de movimiento.
/// </remarks>
[DisallowMultipleComponent]
public class SensorApoyoAlmacen : ApoyoPieza { }
