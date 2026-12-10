using UnityEngine;

// Datos y reglas de clasificación. No mueve actuadores ni lee objetos por nombre.
[System.Serializable]
public class ConfiguracionClasificacion
{
    public enum Criterio { Material, Altura, Color }
    public enum GrupoMaterial { Metalicas, Plasticas }
    public enum GrupoAltura { Milimetros15, Milimetros18 }
    public enum Categoria { SinClasificar, Metalica, Plastica, Altura15mm, Altura18mm, Blanca, Negra }
    public enum Almacen { SinAsignar, Almacen1, Almacen2 }

    [SerializeField] private Criterio criterio = Criterio.Material;
    [SerializeField] private GrupoMaterial materialAlmacen1 = GrupoMaterial.Metalicas;
    [SerializeField] private GrupoAltura alturaAlmacen1 = GrupoAltura.Milimetros15;
    [SerializeField] private SensorColor.ColorPieza colorAlmacen1 = SensorColor.ColorPieza.Blanco;
    [Tooltip("Lectura de S3 con una pieza conocida de 15 mm, en unidades Unity.")]
    [SerializeField] private float lectura15mm;
    [Tooltip("Lectura de S3 con una pieza conocida de 18 mm, en unidades Unity.")]
    [SerializeField] private float lectura18mm;
    [Tooltip("Margen por encima y por debajo de cada lectura, en unidades Unity.")]
    [SerializeField] private float toleranciaAltura;

    internal float Patron18 => lectura18mm;
    internal float Tolerancia => toleranciaAltura;

    internal void ConfigurarCasoDePrueba(Criterio regla)
    {
        criterio = regla;
        colorAlmacen1 = SensorColor.ColorPieza.Blanco;
        materialAlmacen1 = GrupoMaterial.Metalicas;
        alturaAlmacen1 = GrupoAltura.Milimetros15;
    }

    public string Validar()
    {
        if (criterio == Criterio.Material)
            return materialAlmacen1 == GrupoMaterial.Metalicas ||
                materialAlmacen1 == GrupoMaterial.Plasticas
                ? "" : "La categoría de material del almacén 1 no es válida.";
        if (criterio == Criterio.Color)
            return CategoriaColor(colorAlmacen1) != Categoria.SinClasificar
                ? "" : "Selecciona el color que recibe el almacén 1.";
        if (criterio != Criterio.Altura)
            return "Selecciona Material, Altura o Color como criterio.";
        if (alturaAlmacen1 != GrupoAltura.Milimetros15 &&
            alturaAlmacen1 != GrupoAltura.Milimetros18)
            return "La categoría de altura del almacén 1 no es válida.";
        if (!EsPositivoFinito(lectura15mm) || !EsPositivoFinito(lectura18mm) ||
            !EsPositivoFinito(toleranciaAltura))
            return "Para clasificar por altura, ingresá las lecturas de S3 para 15 y 18 mm y una tolerancia positiva.";
        if (lectura18mm <= lectura15mm)
            return "La lectura de altura de 18 mm debe ser mayor que la de 15 mm.";
        if (toleranciaAltura >= (lectura18mm - lectura15mm) * 0.5f)
            return "La tolerancia hace que los intervalos de 15 y 18 mm se toquen o se superpongan. Reducila.";
        return "";
    }

    private static Categoria CategoriaColor(SensorColor.ColorPieza color)
    {
        switch (color)
        {
            case SensorColor.ColorPieza.Blanco: return Categoria.Blanca;
            case SensorColor.ColorPieza.Negro: return Categoria.Negra;
            default: return Categoria.SinClasificar;
        }
    }

    public Categoria Clasificar(MedicionesMesa.MaterialPieza material, float altura,
        SensorColor.ColorPieza color = SensorColor.ColorPieza.Desconocido)
    {
        if (color == SensorColor.ColorPieza.Rojo || !string.IsNullOrEmpty(Validar()))
            return Categoria.SinClasificar;
        if (criterio == Criterio.Material)
        {
            if (material == MedicionesMesa.MaterialPieza.Metalica)
                return Categoria.Metalica;
            if (material == MedicionesMesa.MaterialPieza.Plastica)
                return Categoria.Plastica;
            return Categoria.SinClasificar;
        }
        if (criterio == Criterio.Color) return CategoriaColor(color);
        if (!EsPositivoFinito(altura))
            return Categoria.SinClasificar;
        bool coincide15 = Mathf.Abs(altura - lectura15mm) <= toleranciaAltura;
        bool coincide18 = Mathf.Abs(altura - lectura18mm) <= toleranciaAltura;
        if (coincide15 == coincide18)
            return Categoria.SinClasificar;
        return coincide15 ? Categoria.Altura15mm : Categoria.Altura18mm;
    }

    public Almacen AlmacenPara(Categoria categoria)
    {
        if (!string.IsNullOrEmpty(Validar()))
            return Almacen.SinAsignar;
        if (criterio == Criterio.Material)
        {
            if (categoria != Categoria.Metalica && categoria != Categoria.Plastica)
                return Almacen.SinAsignar;
            bool esMetal = categoria == Categoria.Metalica;
            return esMetal == (materialAlmacen1 == GrupoMaterial.Metalicas)
                ? Almacen.Almacen1 : Almacen.Almacen2;
        }
        if (criterio == Criterio.Color)
        {
            if (categoria != Categoria.Blanca && categoria != Categoria.Negra)
                return Almacen.SinAsignar;
            return categoria == CategoriaColor(colorAlmacen1) ? Almacen.Almacen1 : Almacen.Almacen2;
        }
        if (categoria != Categoria.Altura15mm && categoria != Categoria.Altura18mm)
            return Almacen.SinAsignar;
        bool es15 = categoria == Categoria.Altura15mm;
        return es15 == (alturaAlmacen1 == GrupoAltura.Milimetros15)
            ? Almacen.Almacen1 : Almacen.Almacen2;
    }

    public string CategoriaAlmacen1 => criterio == Criterio.Material
        ? (materialAlmacen1 == GrupoMaterial.Metalicas ? "Metálicas" : "Plásticas")
        : criterio == Criterio.Color ? colorAlmacen1.ToString()
        : (alturaAlmacen1 == GrupoAltura.Milimetros15 ? "15 mm" : "18 mm");
    public string CategoriaAlmacen2 => criterio == Criterio.Material
        ? (materialAlmacen1 == GrupoMaterial.Metalicas ? "Plásticas" : "Metálicas")
        : criterio == Criterio.Color ? (colorAlmacen1 == SensorColor.ColorPieza.Blanco ? "Negro" : "Blanco")
        : (alturaAlmacen1 == GrupoAltura.Milimetros15 ? "18 mm" : "15 mm");
    public string Descripcion => criterio + " | Almacén 1: " + CategoriaAlmacen1 +
        " | Almacén 2: " + CategoriaAlmacen2;

    public bool EnMilimetros(float lectura, out float mm)
    {
        mm = 0f;
        if (!EsPositivoFinito(lectura15mm) || !EsPositivoFinito(lectura18mm) || lectura18mm <= lectura15mm)
            return false;
        mm = 15f + 3f * (lectura - lectura15mm) / (lectura18mm - lectura15mm);
        return true;
    }

    public ConfiguracionClasificacion Copiar()
    {
        return new ConfiguracionClasificacion
        {
            criterio = this.criterio,
            materialAlmacen1 = this.materialAlmacen1,
            alturaAlmacen1 = this.alturaAlmacen1,
            colorAlmacen1 = this.colorAlmacen1,
            lectura15mm = this.lectura15mm,
            lectura18mm = this.lectura18mm,
            toleranciaAltura = this.toleranciaAltura
        };
    }

    private static bool EsPositivoFinito(float valor)
    {
        return valor > 0f && !float.IsNaN(valor) && !float.IsInfinity(valor);
    }
}
