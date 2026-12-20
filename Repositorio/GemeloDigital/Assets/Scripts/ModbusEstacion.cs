using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// El ordinal selecciona el registro de consigna. La mesa, la cinta y los ejes horizontal y
/// vertical usan %MW10, %MW20, %MW30 y %MW40 en ese orden.
/// </summary>
public enum EjeEstacion { Mesa, CintaPiezas, PorticoH, PorticoV }

// Direcciones de las bobinas del protocolo marcha/fin del programa ST.
/// <summary>
/// Pareja de marcas de marcha y fin configurada en la escena para un eje. Son direcciones de
/// bobinas y no salidas físicas.
/// </summary>
[Serializable]
internal struct MarcasMotorPlc
{
    public int marcha, fin;
    internal MarcasMotorPlc(int marcha, int fin) { this.marcha = marcha; this.fin = fin; }
}

/// <summary>
/// Estado de la petición de marcha. La confirmación no constituye una lectura de posición.
/// </summary>
internal enum RespuestaMarcha { Pendiente, Confirmada, Rechazada }

// Una conexión TCP para todas las lecturas y escrituras de la estación.
/// <summary>
/// Codifica las peticiones de Modbus TCP y valida las respuestas recibidas por el flujo de red.
/// </summary>
/// <remarks>
/// El archivo también contiene SesionEstacion, que crea el hilo de comunicación y gestiona las
/// marcas. El acceso desde la escena se realiza mediante LectorModbusM100. Revisar el identificador
/// de transacción, la unidad y la función en Intercambiar. El hilo trabaja con datos de protocolo y
/// no accede a GameObjects.
/// </remarks>
internal sealed class ModbusEstacion
{
    private readonly NetworkStream red;
    private readonly byte unidad;
    private ushort id;
    private readonly byte[] cabecera = new byte[7], salida = new byte[14], entrada = new byte[253];

    internal ModbusEstacion(NetworkStream red, byte unidad)
    {
        this.red = red;
        this.unidad = unidad;
    }

    /// <summary>
    /// Solicita un bloque de bobinas mediante FC01 y comprueba el tamaño de la respuesta.
    /// </summary>
    internal void LeerMarcas(int primera, int cantidad, byte[] destino)
    {
        Intercambiar(1, primera, cantidad, 0, destino.Length + 2);
        if (entrada[1] != destino.Length) throw new IOException("Cantidad de marcas inesperada.");
        Buffer.BlockCopy(entrada, 2, destino, 0, destino.Length);
    }

    /// <summary>
    /// Extrae un bit del bloque empaquetado tomando como origen la primera dirección leída.
    /// </summary>
    internal static bool Marca(byte[] bloque, int primera, int bit)
    {
        int i = bit - primera;
        return (bloque[i / 8] & (1 << (i % 8))) != 0;
    }

    /// <summary>
    /// Envía mediante FC05 el estado solicitado para una bobina individual.
    /// </summary>
    internal void EscribirBit(int direccion, bool activo) => Intercambiar(5, direccion, activo ? 0xff00 : 0, 0, 5);
    /// <summary>
    /// Codifica la consigna firmada de 16 bits en el registro de movimiento mediante FC06.
    /// </summary>
    internal void EscribirPulsos(int registro, int pulsos) => Intercambiar(6, registro, unchecked((ushort)(short)pulsos), 0, 5);
    /// <summary>
    /// Actualiza juntas las órdenes de sentido de la banda en %M208 y %M209 mediante FC15.
    /// </summary>
    internal void EscribirBanda(int sentido) => Intercambiar(15, 208, 2, sentido, 5);

    /// <summary>
    /// Envía una transacción y rechaza respuestas con cabecera, función, longitud o confirmación de
    /// escritura inesperadas.
    /// </summary>
    private void Intercambiar(byte funcion, int direccion, int valor, int bits, int esperado)
    {
        ++id;
        salida[0] = (byte)(id >> 8);
        salida[1] = (byte)id;
        salida[5] = (byte)(funcion == 15 ? 8 : 6);
        salida[6] = unidad;
        salida[7] = funcion;
        salida[8] = (byte)(direccion >> 8);
        salida[9] = (byte)direccion;
        salida[10] = (byte)(valor >> 8);
        salida[11] = (byte)valor;
        salida[12] = 1;
        salida[13] = (byte)bits;
        red.Write(salida, 0, funcion == 15 ? 14 : 12);
        LeerExacto(cabecera, 7);
        int longitud = ((cabecera[4] << 8) | cabecera[5]) - 1;
        if (cabecera[0] != salida[0] || cabecera[1] != salida[1] ||
            cabecera[2] != 0 || cabecera[3] != 0 || cabecera[6] != unidad ||
            (longitud != esperado && longitud != 2))
            throw new IOException("Cabecera Modbus inesperada.");
        LeerExacto(entrada, longitud);
        if (longitud == 2 && entrada[0] == (funcion | 128))
            throw new IOException($"El PLC rechazó FC{funcion} en {direccion} (0x{entrada[1]:X2}).");
        if (longitud != esperado || entrada[0] != funcion)
            throw new IOException("Función o longitud Modbus inesperada.");
        if (funcion != 1 && (entrada[1] != salida[8] || entrada[2] != salida[9] ||
            entrada[3] != salida[10] || entrada[4] != salida[11]))
            throw new IOException("El PLC no confirmó la escritura solicitada.");
    }

    /// <summary>
    /// Reúne fragmentos del flujo TCP hasta completar la longitud solicitada o detectar el cierre
    /// de la conexión.
    /// </summary>
    private void LeerExacto(byte[] datos, int longitud)
    {
        int recibidos = 0;
        while (recibidos < longitud)
        {
            int n = red.Read(datos, recibidos, longitud - recibidos);
            if (n == 0) throw new EndOfStreamException("El PLC cerró la conexión.");
            recibidos += n;
        }
    }
}

// Transporte y protocolo de marcha/fin. El hilo no usa objetos de Unity.
/// <summary>
/// Coordina el sondeo en segundo plano, la vigencia de las muestras y las órdenes que pueden estar
/// pendientes entre lecturas.
/// </summary>
internal sealed class SesionEstacion
{
    private enum Fase { Libre, Pedida, EsperandoFinEnCero, EsperandoFin, EsperandoRearme }
    /// <summary>
    /// Conserva el registro, la petición, las dos marcas y el plazo de un único eje.
    /// </summary>
    private sealed class Motor
    {
        internal readonly int registro, marcha, fin;
        internal volatile Fase fase;
        internal volatile RespuestaMarcha respuesta;
        internal int pulsos;
        internal long limite;
        internal volatile bool cancelar;
        internal bool propio, automatico;
        internal Motor(int registro, MarcasMotorPlc marcas)
        {
            this.registro = registro;
            marcha = marcas.marcha;
            fin = marcas.fin;
        }
    }

    private readonly Motor[] motores = new Motor[4];
    private readonly bool soloLectura;
    private readonly string host;
    private readonly int puerto, intervalo;
    private readonly byte unidad;
    private readonly object puerta = new object();
    private readonly ManualResetEvent parar;
    private readonly byte[] muestra, recibida;
    private readonly int primeraMarca, cantidadMarcas;
    private readonly Thread hilo;
    private long ultimaLectura, latido;
    private volatile int deseadas;
    private int propias;
    private bool? pistonGuardado, brazoEnPosicion2;
    private bool ordenValvulaGeneral;
    private bool conservarNeumatica;
    private volatile bool bloqueada;
    private string mensaje = "Conectando…";
    private volatile string ultimaOrden;

    internal SesionEstacion(string host, int puerto, byte unidad, int intervalo, MarcasMotorPlc[] marcas, bool soloLectura)
    {
        this.soloLectura = soloLectura;
        this.host = host;
        this.puerto = puerto;
        this.unidad = unidad;
        this.intervalo = intervalo;
        // Conserva la ventana original y amplíala si la aplicación del PLC usa otras marcas.
        int primera = 11, ultima = 251;
        var asignadas = new HashSet<int>();
        for (int i = 0; i < motores.Length; i++)
        {
            MarcasMotorPlc par = marcas[i];
            foreach (int bit in new[] { par.marcha, par.fin })
            {
                if (bit < 0 || bit > ushort.MaxValue || (bit >= 100 && bit <= 116) ||
                    (bit >= 200 && bit <= 209) || !asignadas.Add(bit))
                    throw new ArgumentException($"%M{bit} no es válida para {((EjeEstacion)i)}. Revisa marcas duplicadas o reservadas.");
                primera = Math.Min(primera, bit);
                ultima = Math.Max(ultima, bit);
            }
            motores[i] = new Motor(10 * (i + 1), par);
        }
        primeraMarca = primera;
        cantidadMarcas = ultima - primera + 1;
        if (cantidadMarcas > 2000) throw new ArgumentException("La ventana de lectura supera las 2000 bobinas de FC01.");
        muestra = new byte[(cantidadMarcas + 7) / 8];
        recibida = new byte[muestra.Length];
        parar = new ManualResetEvent(false);
        latido = Ahora;
        hilo = new Thread(Ejecutar) { IsBackground = true, Name = "Modbus de la estación" };
        hilo.Start();
    }

    private static long Ahora => Stopwatch.GetTimestamp();
    private static long Plazo(double segundos) => Ahora + (long)(segundos * Stopwatch.Frequency);
    private static bool Vigente(long marca) => marca != 0 && Ahora - marca < Stopwatch.Frequency;
    private bool Lista => !bloqueada && Vigente(ultimaLectura);
    internal bool EnLinea { get { lock (puerta) return Lista; } }
    internal string Estado
    {
        get
        {
            lock (puerta)
                return !bloqueada && ultimaLectura != 0 && !Vigente(ultimaLectura)
                    ? "La lectura del PLC ha vencido." : mensaje;
        }
    }
    internal string UltimaOrden => ultimaOrden;
    /// <summary>
    /// Obtiene la respuesta de marcha del eje sin interpretar el desplazamiento físico.
    /// </summary>
    internal RespuestaMarcha Respuesta(EjeEstacion eje) => motores[(int)eje].respuesta;

    /// <summary>
    /// Comprueba el intervalo de direcciones y la antigüedad de la muestra bajo el bloqueo de
    /// acceso compartido.
    /// </summary>
    internal bool LeerBit(int bit, out bool valor)
    {
        lock (puerta)
        {
            valor = false;
            if (bit < primeraMarca || bit >= primeraMarca + cantidadMarcas || !Vigente(ultimaLectura)) return false;
            valor = ModbusEstacion.Marca(muestra, primeraMarca, bit);
            return true;
        }
    }

    // Ambas marcas pertenecen al mismo bloque FC01 ya recibido.
    /// <summary>
    /// Extrae %M114 y %M100 del mismo bloque leído sin mezclar instantes de sondeo.
    /// </summary>
    internal bool LeerEntrada(out bool haz, out bool tope)
    {
        lock (puerta)
        {
            haz = tope = false;
            if (!Lista) return false;
            haz = ModbusEstacion.Marca(muestra, primeraMarca, 114);
            tope = ModbusEstacion.Marca(muestra, primeraMarca, 100);
            return true;
        }
    }

    /// <summary>
    /// Publica el latido de Unity y los estados deseados para el hilo de comunicaciones.
    /// </summary>
    internal void ActualizarSalidas(int mascara, bool? guardarPiston, bool? llevarBrazoAPosicion2)
    {
        lock (puerta)
        {
            latido = Ahora;
            deseadas = !soloLectura && Lista ? mascara : 0;
            pistonGuardado = guardarPiston;
            brazoEnPosicion2 = llevarBrazoAPosicion2;
        }
    }

    /// <summary>
    /// Indica si la máquina de estados del eje se encuentra fuera de la fase libre.
    /// </summary>
    internal bool Ocupado(EjeEstacion eje)
    {
        lock (puerta) return motores[(int)eje].fase != Fase.Libre;
    }

    /// <summary>
    /// Admite una consigna válida solo si la sesión permite escritura y el eje está libre.
    /// </summary>
    internal bool Pedir(EjeEstacion eje, int pulsos, bool automatico)
    {
        lock (puerta)
        {
            Motor m = motores[(int)eje];
            if (soloLectura || !Lista || m.fase != Fase.Libre || pulsos == 0 || Math.Abs((long)pulsos) > 32767) return false;
            m.pulsos = pulsos;
            m.cancelar = false;
            m.automatico = automatico;
            m.respuesta = RespuestaMarcha.Pendiente;
            m.fase = Fase.Pedida;
            return true;
        }
    }

    /// <summary>
    /// Marca la orden del eje para que el hilo de comunicación gestione su cancelación.
    /// </summary>
    internal void Cancelar(EjeEstacion eje)
    {
        lock (puerta) motores[(int)eje].cancelar = true;
    }

    /// <summary>
    /// Conserva la primera causa, inhibe nuevas salidas y solicita cancelar las órdenes de marcha.
    /// </summary>
    internal void Bloquear(string motivo)
    {
        lock (puerta)
        {
            if (!bloqueada) mensaje = motivo;
            bloqueada = true;
            deseadas = 0;
            foreach (Motor m in motores) m.cancelar = true;
        }
    }

    /// <summary>
    /// Solicita la salida del hilo y espera a que termine antes de liberar la señal de cierre.
    /// </summary>
    internal void Cerrar()
    {
        parar.Set();
        hilo.Join();
        parar.Dispose();
    }

    /// <summary>
    /// Mantiene la conexión y publica las lecturas. El envío de órdenes depende de la modalidad
    /// fijada al crear la sesión.
    /// </summary>
    private void Ejecutar()
    {
        while (!parar.WaitOne(0))
        {
            try
            {
                using (var cliente = new TcpClient())
                {
                    Task conectar = cliente.ConnectAsync(host, puerto);
                    if (WaitHandle.WaitAny(new[] { (WaitHandle)parar, ((IAsyncResult)conectar).AsyncWaitHandle }, 1200) == 0) return;
                    if (!conectar.IsCompleted) throw new TimeoutException("El PLC no respondió.");
                    conectar.GetAwaiter().GetResult();
                    cliente.NoDelay = true;
                    cliente.ReceiveTimeout = cliente.SendTimeout = 350;
                    var plc = new ModbusEstacion(cliente.GetStream(), unidad);
                    bool cierreNormal = false;
                    try
                    {
                        do
                        {
                            plc.LeerMarcas(primeraMarca, cantidadMarcas, recibida);
                            long instanteLectura = Ahora;
                            lock (puerta)
                            {
                                if ((ordenValvulaGeneral || propias != 0 || HayMotorActivo()) &&
                                    (!Vigente(latido) || (ultimaLectura != 0 && !Vigente(ultimaLectura))))
                                {
                                    conservarNeumatica = true;
                                    Bloquear("Comunicación o ejecución interrumpida. Reinicia Play.");
                                }
                            }
                            if (!soloLectura && (bloqueada || parar.WaitOne(0))) Liberar(plc);
                            else if (!soloLectura)
                            {
                                AplicarValvulasPosicion(plc);
                                AplicarSalidas(plc);
                                foreach (Motor m in motores) ActualizarMotor(plc, m);
                            }
                            lock (puerta)
                            {
                                if (!bloqueada) mensaje = "En línea";
                                Buffer.BlockCopy(recibida, 0, muestra, 0, muestra.Length);
                                ultimaLectura = instanteLectura;
                            }
                        } while (!parar.WaitOne(intervalo));
                        cierreNormal = true;
                    }
                    finally
                    {
                        if (!soloLectura)
                        {
                            if (!cierreNormal) conservarNeumatica = true;
                            Liberar(plc);
                            if (cierreNormal && !bloqueada && ordenValvulaGeneral)
                                plc.EscribirBit(200, false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                lock (puerta)
                {
                    if (ultimaLectura != 0 || ordenValvulaGeneral || propias != 0 || HayMotorActivo())
                        Bloquear("Comunicación interrumpida. " + ex.Message + " Reinicia Play.");
                    else if (!bloqueada) mensaje = "Sin conexión. " + ex.Message;
                    ultimaLectura = 0;
                    deseadas = 0;
                }
                if (parar.WaitOne(750)) return;
            }
        }
    }

    private bool HayMotorActivo()
    {
        foreach (Motor m in motores) if (m.fase != Fase.Libre) return true;
        return false;
    }

    /// <summary>
    /// Gestiona la válvula general, el pistón y las dos órdenes del brazo. Antes de activar un
    /// sentido espera la desactivación del contrario.
    /// </summary>
    private void AplicarValvulasPosicion(ModbusEstacion plc)
    {
        if (bloqueada || parar.WaitOne(0)) return;
        if (!ordenValvulaGeneral || !MarcaRecibida(200))
        {
            ordenValvulaGeneral = true;
            plc.EscribirBit(200, true);
        }

        bool? guardarPiston, irAPosicion2;
        lock (puerta)
        {
            guardarPiston = pistonGuardado;
            irAPosicion2 = brazoEnPosicion2;
        }
        if (bloqueada || parar.WaitOne(0)) return;
        if (guardarPiston.HasValue && MarcaRecibida(201) != guardarPiston.Value)
            plc.EscribirBit(201, guardarPiston.Value);

        if (!irAPosicion2.HasValue || bloqueada || parar.WaitOne(0)) return;
        int destino = irAPosicion2.Value ? 202 : 203;
        int opuesta = irAPosicion2.Value ? 203 : 202;

        // El siguiente FC01 debe confirmar que la opuesta está apagada.
        if (MarcaRecibida(opuesta))
        {
            plc.EscribirBit(opuesta, false);
            return;
        }
        if (!MarcaRecibida(destino))
            plc.EscribirBit(destino, true);
    }

    /// <summary>
    /// Actualiza las salidas auxiliares por cambio de estado y conserva el conjunto de órdenes
    /// asumidas por la sesión.
    /// </summary>
    private void AplicarSalidas(ModbusEstacion plc)
    {
        int orden = deseadas;
        for (int i = 3; i < 7; ++i)
        {
            if (bloqueada || parar.WaitOne(0)) return;
            int mascara = 1 << i;
            bool activar = (orden & mascara) != 0;
            if (activar == ((propias & mascara) != 0)) continue;
            if (activar)
            {
                if (MarcaRecibida(201 + i)) throw new IOException($"%M{201 + i} ya está activa en el PLC.");
                propias |= mascara; // También si se pierde la confirmación.
            }
            plc.EscribirBit(201 + i, activar);
            if (!activar) propias &= ~mascara;
        }
        if (bloqueada || parar.WaitOne(0)) return;
        int banda = (orden >> 7) & 3;
        if (banda == ((propias >> 7) & 3)) return;
        if ((propias >> 7) == 0 && (MarcaRecibida(208) || MarcaRecibida(209)))
            throw new IOException("La banda ya tiene una orden en el PLC.");
        propias |= banda << 7;
        plc.EscribirBanda(banda);
        propias = (propias & 127) | (banda << 7);
    }

    private bool MarcaRecibida(int bit) => ModbusEstacion.Marca(recibida, primeraMarca, bit);

    private void Rechazar(Motor m, string motivo)
    {
        ultimaOrden = $"%MW{m.registro}. {motivo}";
        m.respuesta = RespuestaMarcha.Rechazada;
        if (m.automatico) Bloquear(ultimaOrden);
        m.fase = Fase.Libre;
    }

    /// <summary>
    /// Escribe la consigna, comprueba el estado de fin, solicita marcha y espera el rearme con
    /// límites de tiempo.
    /// </summary>
    private void ActualizarMotor(ModbusEstacion plc, Motor m)
    {
        if (m.fase == Fase.Libre || bloqueada || parar.WaitOne(0)) return;
        bool fin = MarcaRecibida(m.fin);
        bool marcha = MarcaRecibida(m.marcha);
        switch (m.fase)
        {
            case Fase.Pedida:
            case Fase.EsperandoFinEnCero:
                if (m.cancelar)
                {
                    ultimaOrden = $"%MW{m.registro}. Orden cancelada antes de la marcha.";
                    m.respuesta = RespuestaMarcha.Rechazada;
                    m.fase = Fase.Libre;
                    return;
                }
                if (marcha)
                {
                    string accion = m.fase == Fase.Pedida ? "Consigna sin enviar." : "Consigna escrita.";
                    Rechazar(m, $"{accion} %M{m.marcha}=1 antes del arranque de Unity. Comprueba quién mantiene la marcha.");
                    return;
                }
                if (m.fase == Fase.Pedida)
                {
                    // Con PV=0 el fin del CTU puede estar activo aun en reposo.
                    // Cargar primero el nuevo PV con marcha baja y volver a leer el PLC.
                    plc.EscribirPulsos(m.registro, m.pulsos);
                    ultimaOrden = $"%MW{m.registro}={m.pulsos} escrita. Esperando %M{m.fin}=0 para activar %M{m.marcha}.";
                    m.limite = Plazo(3);
                    m.fase = Fase.EsperandoFinEnCero;
                    return;
                }
                if (fin)
                {
                    if (Ahora > m.limite)
                        Rechazar(m, $"Consigna {m.pulsos} escrita. %M{m.marcha}=0 y %M{m.fin}=1. Revisa el fin del contador.");
                    return;
                }
                if (m.cancelar || bloqueada || parar.WaitOne(0)) return;
                m.propio = true;
                plc.EscribirBit(m.marcha, true);
                m.respuesta = RespuestaMarcha.Confirmada;
                ultimaOrden = $"%MW{m.registro}={m.pulsos}. Escritura de %M{m.marcha}=1 confirmada. Esperando %M{m.fin}=1.";
                m.limite = Plazo(3 + Math.Abs(m.pulsos) * 0.15);
                m.fase = Fase.EsperandoFin;
                return;
            case Fase.EsperandoFin:
                if (!marcha && !fin && !m.cancelar)
                {
                    m.propio = false;
                    Rechazar(m, $"Escritura de %M{m.marcha}=1 confirmada. El PLC devolvió %M{m.marcha}=0 y %M{m.fin}=0 antes de confirmar el fin.");
                    return;
                }
                if (fin || m.cancelar)
                {
                    if (marcha) plc.EscribirBit(m.marcha, false);
                    m.propio = false;
                    ultimaOrden = m.cancelar
                        ? $"%MW{m.registro}. Marcha retirada. Esperando el rearme."
                        : $"%MW{m.registro}={m.pulsos}. Marcha %M{m.marcha}=1 confirmada, fin %M{m.fin}=1 recibido. Esperando el rearme.";
                    m.fase = Fase.EsperandoRearme;
                    m.limite = Plazo(3);
                }
                else if (Ahora > m.limite)
                {
                    plc.EscribirBit(m.marcha, false);
                    m.propio = false;
                    Rechazar(m, $"Se envió la marcha. %M{m.fin} no llegó a 1 a tiempo. Unity retiró %M{m.marcha}.");
                }
                return;
            case Fase.EsperandoRearme:
                if (!fin && !marcha)
                {
                    ultimaOrden = m.cancelar
                        ? $"%MW{m.registro}. Marcha cancelada. %M{m.marcha}=0 y %M{m.fin}=0."
                        : $"%MW{m.registro}={m.pulsos}. Marcha %M{m.marcha}=1 confirmada, fin %M{m.fin}=1 recibido. Ambos volvieron a 0.";
                    m.fase = Fase.Libre;
                }
                else if (Ahora > m.limite)
                    Rechazar(m, $"La orden terminó. Rearme pendiente con %M{m.marcha}={(marcha ? 1 : 0)} y %M{m.fin}={(fin ? 1 : 0)}.");
                return;
        }
    }

    /// <summary>
    /// Intenta retirar las órdenes propias según el estado del enlace y la política de conservación
    /// neumática.
    /// </summary>
    private void Liberar(ModbusEstacion plc)
    {
        deseadas = 0;
        for (int i = 3; !conservarNeumatica && i < 7; ++i)
        {
            int mascara = 1 << i;
            if ((propias & mascara) == 0) continue;
            plc.EscribirBit(201 + i, false);
            propias &= ~mascara;
        }
        if ((propias >> 7) != 0)
        {
            plc.EscribirBanda(0);
            propias &= 127;
        }
        foreach (Motor m in motores)
        {
            if (m.propio) plc.EscribirBit(m.marcha, false);
            m.propio = false;
            m.fase = Fase.Libre;
        }
    }
}

