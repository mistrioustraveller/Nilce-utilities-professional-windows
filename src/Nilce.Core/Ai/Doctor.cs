using Nilce.Core.DeepScan;
using Nilce.Core.Scanning;

namespace Nilce.Core.Ai;

public sealed record DoctorResult(bool Recognised, string Understood, IReadOnlyList<string> Evidence, IReadOnlyList<Proposal> Plan, bool Spanish);

/// <summary>
/// The AI Doctor: the person describes a problem in their own words (English or Spanish); the doctor works out the likely causes,
/// checks them against real measurements from this computer, and builds a repair plan from NILCE's allowlisted operations.
/// It never runs anything itself; every step in the plan is a button the user presses and confirms.
/// </summary>
public static class DoctorEngine
{
    private static readonly string[] SpanishMarkers = { " mi ", "mi ", "está", "esta ", "lento", "lenta", "computador", "computadora", "no puedo", "tarda", "se congela", "problema", "mucho", "ñ", "¿", "pantalla azul", "anuncios", "publicidad", "internet no" };

    private static bool Has(string t, params string[] words) => words.Any(w => t.Contains(w, StringComparison.OrdinalIgnoreCase));

    public static DoctorResult Diagnose(string complaint, AssistantContext c)
    {
        string t = " " + (complaint ?? "").Trim() + " ";
        bool es = SpanishMarkers.Any(m => t.Contains(m, StringComparison.OrdinalIgnoreCase));
        string T(string spanish, string english) => es ? spanish : english;

        var evidence = new List<string>();
        var plan = new List<Proposal>();
        var seen = new HashSet<string>();
        var symptoms = new List<string>();
        void Add(Proposal p) { if (seen.Add(p.CheckId + "|" + p.ActionId)) plan.Add(p); }
        Proposal P(string id, string problem, string detail, Severity sev, ScanCategory cat, string fix, FixKind kind, string? action, bool admin, string risk) =>
            new(id, problem, detail, sev, cat, fix, kind, action, admin, risk);

        var live = c.Live; var status = c.Status;
        double? ram = live?.Memory.IsAvailable == true ? live.Memory.Value.UsedPercent : null;
        double? cpu = live?.CpuUsagePercent.IsAvailable == true ? live.CpuUsagePercent.Value : null;
        var sysDrive = live?.Drives.IsAvailable == true ? live.Drives.Value.FirstOrDefault(d => d.IsSystemDrive) : null;
        int? startup = status?.StartupItems.IsAvailable == true ? status.StartupItems.Value.Count : null;
        double? uptimeDays = live?.Uptime.IsAvailable == true ? live.Uptime.Value.TotalDays : null;

        bool slow = Has(t, "slow", "lag", "sluggish", "takes forever", "lento", "lenta", "tarda", "demora", "pesada", "pesado", "rendimiento", "performance");
        bool freeze = Has(t, "freez", "frozen", "hang", "not responding", "no responde", "congela", "cuelga", "trabado", "trabada", "se pega");
        bool net = Has(t, "internet", "wifi", "wi-fi", "network", "no connection", "no carga", "página", "pagina", "website", "conexión", "conexion", "red ", "dns");
        bool disk = Has(t, "disk full", "no space", "storage", "espacio", "disco lleno", "disco", "almacenamiento", "full");
        bool crash = Has(t, "crash", "blue screen", "bsod", "error", "restarts", "reinicia", "pantalla azul", "se apaga", "cierra solo", "closes by itself");
        bool malware = Has(t, "virus", "malware", "spyware", "popup", "pop-up", "ads", "anuncio", "publicidad", "hacked", "hackeado", "espía", "espia", "keylogger", "browser changed", "navegador", "redirect", "redirige", "ransom", "trojan", "troyano", "unknown program", "programa desconocido");
        bool boot = Has(t, "startup", "boot", "start up", "arranque", "inicia", "enciende", "encender", "tarda en iniciar");
        bool heat = Has(t, "hot", "heat", "fan", "noise", "caliente", "ventilador", "calienta", "ruido", "temperatura");
        bool memory = Has(t, "memory", "ram", "memoria");
        bool battery = Has(t, "battery", "batería", "bateria", "dura poco", "drains");

        if (slow || freeze || memory || boot)
        {
            symptoms.Add(T("lentitud o bloqueos", "slowness or freezing"));
            if (ram is { } r) evidence.Add(T($"Memoria en uso: {r:0}%.", $"Memory in use: {r:0}%."));
            if (cpu is { } u) evidence.Add(T($"Procesador ahora: {u:0}%.", $"Processor right now: {u:0}%."));
            if (startup is { } s) evidence.Add(T($"{s} programas se inician con Windows.", $"{s} programs start with Windows."));
            if (uptimeDays is { } d && d >= 3) evidence.Add(T($"El equipo no se reinicia desde hace {d:0} días.", $"The PC has not restarted for {d:0} days."));
            if (c.TopProcesses.Count > 0) evidence.Add(T($"Mayor consumo de memoria: {c.TopProcesses[0].Name} ({c.TopProcesses[0].MemoryMb:0} MB).", $"Largest memory user: {c.TopProcesses[0].Name} ({c.TopProcesses[0].MemoryMb:0} MB)."));
            if (ram >= 75) Add(P("doctor.ram", T("La memoria está casi llena", "Memory is nearly full"), T("Cuando se acaba la memoria Windows usa el disco, que es mucho más lento.", "When memory runs out Windows uses the disk, which is much slower."), Severity.AttentionRequired, ScanCategory.Memory,
                T("Liberar la memoria de programas en segundo plano.", "Release memory held by background programs."), FixKind.Optimize, "opt:ram", false, T("Bajo: los programas siguen funcionando", "Low: programs keep running")));
            if (startup >= 8 || boot) Add(P("doctor.startup", T("Demasiados programas al iniciar", "Too many startup programs"), T("Cada programa al inicio hace más lento el arranque y consume procesador.", "Each startup program slows boot and uses processor time."), Severity.OptimizationAvailable, ScanCategory.Applications,
                T("Desactivar los que no necesitas (reversible).", "Disable the ones you do not need (reversible)."), FixKind.Navigate, "nav:startup", false, T("Bajo: se pueden reactivar", "Low: can be re-enabled")));
            if (cpu >= 60 || slow) Add(P("doctor.cpu", T("Analizar el procesador a fondo", "Analyse the processor in depth"), T("Mide la carga real, el plan de energía y la velocidad del procesador y propone arreglos seguros.", "Measures real load, power plan and processor speed and proposes safe fixes."), Severity.OptimizationAvailable, ScanCategory.Hardware,
                T("Abrir AI Performance Lab.", "Open AI Performance Lab."), FixKind.Navigate, "nav:ailab", false, T("Ninguno", "None")));
            if (sysDrive is { FreePercent: < 15 } || slow) Add(P("doctor.junk", T("Limpiar archivos basura", "Clean junk files"), T("Los temporales y cachés ocupan espacio y ralentizan el disco.", "Temporary files and caches use space and slow the disk."), Severity.OptimizationAvailable, ScanCategory.Storage,
                T("Borrar temporales y cachés seguros (nunca tus documentos).", "Remove safe temporary files and caches (never your documents)."), FixKind.Cleanup, "cleanup:safe", false, T("Bajo", "Low")));
            if (slow && freeze) Add(P("doctor.sfc", T("Reparar archivos de Windows", "Repair Windows files"), T("Los archivos de sistema dañados causan bloqueos.", "Damaged system files cause freezes."), Severity.OptimizationAvailable, ScanCategory.OperatingSystem,
                T("Ejecutar el Comprobador de archivos de sistema.", "Run System File Checker."), FixKind.Repair, "sfc", true, T("Bajo", "Low")));
            if (slow && !malware) Add(P("doctor.guard", T("Descartar malware como causa", "Rule out malware as the cause"), T("Un equipo lento sin explicación puede estar infectado.", "An unexplained slow PC can be infected."), Severity.OptimizationAvailable, ScanCategory.Security,
                T("Abrir el guardián anti-malware y spyware.", "Open the malware and spyware guard."), FixKind.Navigate, "nav:aiguard", false, T("Ninguno: solo lee", "None: read-only")));
        }

        if (net)
        {
            symptoms.Add(T("problemas de internet", "internet problems"));
            Add(P("doctor.dns", T("Limpiar la caché DNS", "Flush the DNS cache"), T("Una caché DNS dañada impide abrir páginas aunque haya conexión.", "A bad DNS cache stops pages opening even when you are connected."), Severity.AttentionRequired, ScanCategory.Network,
                T("Vaciar la caché DNS.", "Flush the DNS cache."), FixKind.Repair, "dns-flush", true, T("Bajo", "Low")));
            Add(P("doctor.winsock", T("Restablecer Winsock", "Reset Winsock"), T("Repara el componente de red de Windows si el problema continúa.", "Repairs the Windows network component if the problem continues."), Severity.OptimizationAvailable, ScanCategory.Network,
                T("Restablecer Winsock (requiere reiniciar).", "Reset Winsock (needs a restart)."), FixKind.Repair, "winsock-reset", true, T("Medio: se crea un punto de restauración", "Medium: a restore point is created")));
            Add(P("doctor.nettools", T("Probar la conexión paso a paso", "Test the connection step by step"), T("Comprueba el adaptador, la puerta de enlace, el DNS e internet.", "Checks the adapter, gateway, DNS and internet."), Severity.OptimizationAvailable, ScanCategory.Network,
                T("Abrir Diagnóstico de red.", "Open Network Diagnostics."), FixKind.Navigate, "nav:network", false, T("Ninguno", "None")));
            if (malware || Has(t, "proxy", "redirect", "redirige")) Add(P("doctor.proxy", T("Revisar el proxy y el archivo hosts", "Check the proxy and hosts file"), T("El spyware cambia el proxy o el archivo hosts para vigilar o desviar tu tráfico.", "Spyware changes the proxy or hosts file to watch or divert your traffic."), Severity.AttentionRequired, ScanCategory.Security,
                T("Abrir el guardián anti-malware y spyware.", "Open the malware and spyware guard."), FixKind.Navigate, "nav:aiguard", false, T("Ninguno: solo lee", "None: read-only")));
        }

        if (disk)
        {
            symptoms.Add(T("poco espacio en disco", "low disk space"));
            if (sysDrive is not null) evidence.Add(T($"Unidad {sysDrive.Name}: {sysDrive.FreePercent:0}% libre.", $"Drive {sysDrive.Name}: {sysDrive.FreePercent:0}% free."));
            Add(P("doctor.junk", T("Limpiar archivos basura", "Clean junk files"), T("Libera espacio sin tocar tus documentos.", "Frees space without touching your documents."), Severity.AttentionRequired, ScanCategory.Storage,
                T("Borrar temporales y cachés seguros.", "Remove safe temporary files and caches."), FixKind.Cleanup, "cleanup:safe", false, T("Bajo", "Low")));
            Add(P("doctor.files", T("Buscar archivos grandes y duplicados", "Find large and duplicate files"), T("Los videos y duplicados suelen ocupar más espacio.", "Videos and duplicates usually take the most space."), Severity.OptimizationAvailable, ScanCategory.Storage,
                T("Abrir el buscador de archivos grandes y duplicados.", "Open the large and duplicate file finder."), FixKind.Navigate, "nav:files", false, T("Ninguno: tú eliges qué borrar", "None: you choose what to delete")));
        }

        if (crash)
        {
            symptoms.Add(T("errores o reinicios", "errors or restarts"));
            Add(P("doctor.sfc", T("Reparar archivos de sistema dañados", "Repair damaged system files"), T("Es la causa más común de errores y pantallas azules.", "The most common cause of errors and blue screens."), Severity.AttentionRequired, ScanCategory.OperatingSystem,
                T("Ejecutar el Comprobador de archivos de sistema.", "Run System File Checker."), FixKind.Repair, "sfc", true, T("Bajo", "Low")));
            Add(P("doctor.dism", T("Reparar el almacén de componentes de Windows", "Repair the Windows component store"), T("Si el comprobador no basta, DISM repara la imagen de Windows.", "If the checker is not enough, DISM repairs the Windows image."), Severity.OptimizationAvailable, ScanCategory.OperatingSystem,
                T("Ejecutar DISM (necesita internet).", "Run DISM (needs internet)."), FixKind.Repair, "dism-restore", true, T("Medio: se crea un punto de restauración", "Medium: a restore point is created")));
            Add(P("doctor.chkdsk", T("Revisar el disco", "Check the disk"), T("Un disco con errores provoca fallos y pérdida de datos.", "A disk with errors causes crashes and data loss."), Severity.OptimizationAvailable, ScanCategory.Storage,
                T("Escaneo del sistema de archivos (solo lectura).", "File system scan (read-only)."), FixKind.Repair, "chkdsk-scan", true, T("Bajo: solo lee", "Low: read-only")));
            if (status?.RestartPending.IsAvailable == true && status.RestartPending.Value) evidence.Add(T("Windows está esperando un reinicio para terminar actualizaciones.", "Windows is waiting for a restart to finish updates."));
        }

        if (malware)
        {
            symptoms.Add(T("posible malware o spyware", "possible malware or spyware"));
            if (status?.Defender.IsAvailable == true && status.Defender.Value.RealTimeProtectionEnabled == false) evidence.Add(T("La protección en tiempo real está desactivada.", "Real-time protection is off."));
            if (c.Suspicious.Count(s => s.Level >= Security.SuspicionLevel.Medium) is > 0 and var n) evidence.Add(T($"{n} programa(s) sospechosos en la última comprobación.", $"{n} suspicious program(s) in the last check."));
            Add(P("doctor.guard", T("Buscar malware y spyware", "Look for malware and spyware"), T("Revisa programas, hosts, proxy, tareas programadas y servicios, y propone reparaciones.", "Checks programs, hosts, proxy, scheduled tasks and services, and proposes repairs."), Severity.Critical, ScanCategory.Security,
                T("Abrir el guardián anti-malware y spyware.", "Open the malware and spyware guard."), FixKind.Navigate, "nav:aiguard", false, T("Ninguno: solo lee", "None: read-only")));
            Add(P("doctor.defender", T("Escaneo completo con Microsoft Defender", "Full Microsoft Defender scan"), T("Defender da el veredicto real sobre los archivos.", "Defender gives the real verdict on files."), Severity.AttentionRequired, ScanCategory.Security,
                T("Ejecutar un análisis completo.", "Run a full scan."), FixKind.Defender, "defender:full", false, T("Bajo: Defender decide", "Low: Defender decides")));
            Add(P("doctor.defupdate", T("Actualizar las definiciones de Defender", "Update Defender definitions"), T("Las definiciones viejas no reconocen amenazas nuevas.", "Old definitions miss new threats."), Severity.OptimizationAvailable, ScanCategory.Security,
                T("Actualizar ahora.", "Update now."), FixKind.Defender, "defender:update", false, T("Bajo", "Low")));
        }

        if (heat)
        {
            symptoms.Add(T("calor o ruido del ventilador", "heat or fan noise"));
            if (cpu is { } u2) evidence.Add(T($"Procesador ahora: {u2:0}%. Un procesador ocupado calienta el equipo.", $"Processor now: {u2:0}%. A busy processor heats the PC."));
            Add(P("doctor.heatcpu", T("Reducir la carga del procesador", "Reduce processor load"), T("Mucha carga en segundo plano sube la temperatura.", "Heavy background load raises the temperature."), Severity.OptimizationAvailable, ScanCategory.Hardware,
                T("Ver qué programa usa el procesador.", "See which program uses the processor."), FixKind.Navigate, "nav:processes", false, T("Ninguno", "None")));
            Add(P("doctor.heatphys", T("Limpieza física", "Physical cleaning"), T("El polvo en rejillas y ventiladores es la causa más común de calor. El software no puede arreglarlo.", "Dust in vents and fans is the most common cause of heat. Software cannot fix it."), Severity.Information, ScanCategory.Hardware,
                T("Apaga el equipo y limpia rejillas y ventiladores con aire comprimido; en portátiles usa una superficie dura.", "Power off and clean the vents and fans with compressed air; use a hard surface for laptops."), FixKind.Manual, null, false, T("Ninguno", "None")));
        }

        if (battery)
        {
            symptoms.Add(T("batería", "battery"));
            Add(P("doctor.battery", T("Ahorrar batería", "Save battery"), T("El desgaste físico de la batería no se repara con software, pero puedes reducir el consumo.", "Physical battery wear cannot be fixed in software, but you can reduce drain."), Severity.OptimizationAvailable, ScanCategory.Hardware,
                T("Cierra programas pesados y usa el plan de ahorro de energía. Revisa el estado de la batería en Hardware.", "Close heavy programs and use the battery saver plan. Check battery health in Hardware."), FixKind.Navigate, "nav:hardware", false, T("Ninguno", "None")));
        }

        if (plan.Count == 0)
        {
            Add(P("doctor.deepscan", T("Escaneo profundo completo", "Full deep scan"), T("No reconocí el síntoma, así que lo mejor es revisar todo.", "I did not recognise the symptom, so the best step is to check everything."), Severity.OptimizationAvailable, ScanCategory.OperatingSystem,
                T("Ejecutar el Deep Scan: revisa disco, memoria, sistema, basura y malware y propone una reparación por cada problema.", "Run the Deep Scan: it checks disk, memory, system, junk and malware and proposes a repair for each problem."), FixKind.Navigate, "nav:deepscan", false, T("Bajo: solo lee", "Low: read-only")));
            return new DoctorResult(false, T("No estoy seguro de qué pasa. Cuéntame más (por ejemplo: \"mi PC está lenta\", \"no tengo internet\", \"salen anuncios\", \"pantalla azul\") o ejecuta el escaneo profundo.", "I am not sure what is wrong yet. Tell me more (for example: \"my PC is slow\", \"no internet\", \"pop-up ads\", \"blue screen\") or run the deep scan."), evidence, plan, es);
        }
        string understood = T($"Entendí: {string.Join(", ", symptoms)}. Esto es lo que midió NILCE y el plan que propongo; tú decides qué aplicar.", $"I understood: {string.Join(", ", symptoms)}. Here is what NILCE measured and the plan I propose; you decide what to apply.");
        if (evidence.Count == 0) evidence.Add(T("No hay mediciones directas para este síntoma; el plan se basa en las causas más comunes.", "There are no direct measurements for this symptom; the plan is based on the most common causes."));
        return new DoctorResult(true, understood, evidence, plan.OrderByDescending(p => p.Severity).ToList(), es);
    }
}
