# RigControl

Software propio de control del rig de simulación, inspirado en Hangar Control de OverKill Simulations
(https://overkillsimulations.com/hangar-control/), adaptado a mis periféricos concretos.

## Estructura (solución `RigControl.slnx`, repo git en rama `main`)

- `src/RigControl.Core/`: biblioteca con todo lo que no es interfaz: dispositivos (`DeviceScanner`,
  `DeviceCatalog`, `DeviceMonitor`), `BravoLights`, y `Bindings/` (motor, perfiles, salidas teclado
  y SimConnect), `Hangar/` (secuencias, prioridad, ventanas), `Mods/` (biblioteca de mods con uniones),
  `Snapshots/` (instantáneas de configuración en .zip), `Ai/` (generar perfiles con Claude), `Sheets/` (hoja de mandos), `Voice/` (órdenes de voz con VoiceAttack) y `Graphics/` (perfiles gráficos de DCS y MSFS para VR).
  Copia `SimConnect.dll` del SDK a la salida de quien la referencia.
- `src/RigProbe/`: consola de sondeo y pruebas (`Program.cs`, `ConsoleInput.cs`).
  `dotnet run --project src/RigProbe -- <comando>`; exe en `src/RigProbe/bin/Debug/net10.0/RigProbe.exe`.
- `src/RigControl/`: app WPF (`dotnet run --project src/RigControl`). MVVM sin librerías
  (`ViewModels/ObservableObject`), vistas en `Views/`.
- `tests/RigControl.Tests/`: pruebas de escenarios en consola, sin paquetes externos
  (`dotnet run --project tests/RigControl.Tests`; `--hardware` añade la prueba que escribe en el
  Bravo real). Ejes, acciones, repetición, luces, DCS-BIOS (con un DCS falso por UDP local) y Hangar.
  Pasarlas antes de cada commit que toque Core.
- `src/RigControl.VoiceAttack/`: complemento para VoiceAttack 1.x (net48, sin referencias a Core); Core lo lleva incrustado y lo instala.
- `src/HapticSeat.*` y `tests/HapticSeat.Tests`: programa aparte para el cojín HF8 Pro (documentación
  en `docs/HapticSeat.md`, léela antes de tocarlo). Sin dependencias con RigControl y en su propio
  proceso a propósito: un fallo nativo en RigControl no debe dejar los motores encendidos. Pasar
  también `dotnet test tests/HapticSeat.Tests` antes de cada commit que lo toque.
- `tools/icono/rigcontrol_icon.py`: genera el icono de la app (`src/RigControl/Assets/RigControl.ico`, caza
  sobre el horizonte, elegido por el usuario el 10/11/2026; vista previa grande en `tools/icono/RigControl.png`).
  `python -I tools/icono/rigcontrol_icon.py src/RigControl/Assets` (necesita Pillow).
- `profiles/`: perfiles de ejemplo/fuente; los que se usan van en `%APPDATA%\RigControl\profiles`.
- El runner (`BindingRunner.Run`) recibe un `CancellationToken`: la consola lo cancela con ESC.
- Core NO escribe en la consola: usa `Log` (Info/Warning/Error/Action, `Log.Sink`). RigProbe lo
  imprime (hora delante de las acciones); la app lo encola y lo vuelca cada 50 ms.
- `RunSession` (Core) = un "run" completo (SimConnect, teclado, fuente de perfiles, runner) con
  estado legible desde otro hilo (SimConnected, SimName, Aircraft, Profile). La consola usa
  `Run(token)`; la app `Start()/Stop()` en un hilo propio con su propia instancia de DirectInput.

## Stack

- .NET 10, C#, Windows 11, x64 (`PlatformTarget` x64 en todos: SimConnect.dll es de 64 bits)
- Vortice.DirectInput para entradas; HidSharp para HID (salidas: LEDs, pantallas)
- IDE: Visual Studio Community 2026
- UI: WPF en `net10.0-windows` con el tema Fluent (`ThemeMode="Dark"` fijo en App.xaml desde el 15/11/2026; aviso
  experimental WPF0001 silenciado). Elegido frente a WinUI 3 (01/11/2026): mismo aspecto Windows 11,
  sin Windows App SDK ni empaquetado, diseñador de VS. Usar colores del tema (DynamicResource /
  SystemColors.AccentColorBrushKey), no pinceles clásicos como ControlBrush (no siguen el modo oscuro).
  Tema "cabina" (15/11/2026, elegido por el usuario: cabina + ilustraciones, solo arte propio, oscuro siempre): en App.xaml
  la paleta (BgBrush #070C12, PanelBrush, PanelBorderBrush, HudGreenBrush #3DFFA0, AmberBrush #FFB23E, TextMutedBrush,
  HeadingFont = Bahnschrift) y las claves de Fluent sustituidas (SystemAccentColor*, AccentFillColor*Brush, fondos, y las de
  "elegido/marcado" de ListBoxItem, DataGrid, CheckBox, RadioButton, ComboBoxItem, ToggleButton/Switch, ProgressBar: sin ellas
  salía el acento de Windows). Acento = verde de cabina #15804F con texto blanco. MainWindow: menú lateral propio (logo
  Assets/Logo.png, iconos Segoe Fluent Icons, elegido con barra verde, radar con barrido animado) y cabecera común de 168 px
  por pantalla (ilustración de Assets/Banners/<pantalla>.jpg, rótulo ámbar, título Bahnschrift, adornos HUD vectoriales);
  las pantallas ya no llevan su título grande. Ilustraciones: arte propio procedural `tools/arte/rigcontrol_arte.py`
  (`python -I tools/arte/rigcontrol_arte.py src/RigControl/Assets/Banners [escena...]`; siluetas genéricas de caza,
  helicóptero y portaaviones dibujadas ahí; semilla fija). Imágenes en recursos: `pack://application:,,,/RigControl;component/...`
  (con el nombre del ensamblado, para que valga también desde el proyecto de capturas fuera de pantalla, que además debe
  poner `app.ThemeMode = Dark` tras `InitializeComponent()` y pintar el fondo: la ventana no tiene fondo en su contenido).
  Tarjeta de aeronave en Perfiles (15/11/2026, petición del usuario): `AircraftArt` elige la imagen del perfil elegido:
  primero una propia en `%APPDATA%\RigControl\aviones\` (nombre del archivo del perfil o de uno de sus "aircraft", .jpg/.png/.webp);
  si no, la ilustración de serie de `Assets/Aircraft` según el tipo (ah64, uh1h, c172; si no, helo por palabras como mi-8, ka-50,
  bell, h135...; si no, jet en DCS y ga en MSFS). Ilustraciones 1500x300 del mismo script: `python -I tools/arte/rigcontrol_arte.py
  src/RigControl/Assets/Aircraft aviones` (siluetas propias de C172, AH-64D con radar en el mástil y UH-1H con patines).

## Periféricos (10 dispositivos, todos con VID:PID único)

| Alias | VID:PID | Uso | Salidas |
|---|---|---|---|
| Moza AB9 + MH16 | 346E:1000 | jet, helo (stick/cíclico) | NO TOCAR: FFB y config de Pit House |
| Throttle F-15EX (Orion Throttle Base II) | 4098:BD64 | jet | output 14 B (protocolo SimAppPro) |
| Pedales WinWing metal | 4098:BEF0 | jet, helo, ga | output 14 B |
| MFD izquierdo (CarrierAce) | 4098:BEE1 | jet | output 14 B |
| MFD derecho (CarrierAce) | 4098:BEE2 | jet | output 14 B |
| PTO 2 (CarrierAce) | 4098:BF05 | jet | output 14 B |
| ICP (ViperAce) | 4098:BF06 | jet | output 64 B (misma orden 0x49; pantalla 200x65 con su protocolo) |
| Colectivo AH-64 (VPC Rotor TCS PLUS) | 3344:832E | helo | interfaz mi_01 = config VPC, NO TOCAR |
| Yoke Alpha (Honeycomb) | 294B:1900 | ga | sin LEDs, ignorar su output |
| Bravo (Honeycomb) | 294B:1901 | ga | feature report 5 B = luces anunciadoras |

Simuladores: DCS World (jets y helicópteros) y MSFS 2024 (aviación general). Vuelo en VR.

## Reglas de diseño

- Identidad de dispositivo: clave `VID:PID:serial` (o `VID:PID` sin serial). Nunca `InstanceGuid`.
- Abrir todo en modo **no exclusivo / compartido**. Conviven SimAppPro, Pit House, VPC Configurator
  y SimHub. Nunca enviar force feedback ni tocar firmware.
- DirectInput y HID se emparejan por VID:PID (válido porque todos son únicos).
- Polling ~60 Hz, sin reflexión ni asignaciones innecesarias en el bucle caliente.
- Catálogo en `%APPDATA%\RigControl\devices.json`, editable a mano; los alias y tags se conservan.

## Estado actual

Comandos de RigProbe: `list [all]`, `monitor`, `catalog`, `bravo-test`, `check <perfil>`, `run <perfil>|auto [--dry]`,
`sim [eventos [filtro]]`, `sim vars <perfil> [s]`, `sim enviar ACCIÓN` (K:/B:/L:/A: suelta; en A: lee el valor antes y después), `il2 [s]` (telemetría de IL-2), `dcs [s]`, `dcs enviar CONTROL [VALOR]`, `dcs leer CONTROL`,
`dcs vigilar [filtro]` (cada cambio de los mandos de la cabina con su posición y descripción: para
comprobar un perfil o saber qué control es cada interruptor; con `run` a la vez; con filtro también luces y salidas, con su valor inicial),
`hangar` (estado de todos, no lanza nada), `hangar <nombre> --dry` (qué haría), `hangar <nombre>` (abre; Ctrl+C cancela), `ventanas <proceso>` (posición de sus ventanas, para `"window"`),
`mods` (estado de cada biblioteca), `mods <conjunto> [--dry]`, `mods importar <biblioteca> [--dry]`,
`instantaneas` (grupos e instantáneas numeradas), `instantaneas crear <grupo|todo> [nombre]`,
`instantaneas comparar <grupo> <n>`, `instantaneas restaurar <grupo> <n>` (pide confirmación),
`voz` (estado de VoiceAttack y frases) / `voz instalar` / `voz natural` (descarga Piper) / `voz decir "texto"` / `voz escuchar [s]` (lo que llega de VoiceAttack, sin ejecutar nada), `ia` (generar perfiles con Claude, ver "Generar perfiles con IA"), `hoja <perfil> [--pdf]` (hoja de mandos, ver abajo), `graficos` / `graficos actual dcs|msfs|il2 [--monitor]` / `graficos guardar dcs|msfs|il2 <nombre> [--monitor]` / `graficos comparar|aplicar <nombre> [--dry]` (perfiles gráficos, ver abajo), `graficos vuelos` (sesiones del visor según Pimax).
- Fase 5, App Hangar (08/11/2026; escenarios con host falso + ping real, pantalla comprobada fuera de
  pantalla; ✅ verificado por el usuario con los programas reales: ningún paso en rojo, MSFS arranca,
  HapticSeat aparece en la bandeja y SimAppPro abre sin aviso de UAC): `Core/Hangar/`
  (`HangarFile`, `HangarRunner`, `IProcessHost`) + pantalla Hangar (`HangarViewModel`, se guarda sola).
  `%APPDATA%\RigControl\hangar.json` (copia de `profiles/hangar.json`), hangares "DCS World" y
  "MSFS 2024": cada paso = nombre, `target` (ruta con %VARIABLES% o URI), `args`, `process`,
  `waitSeconds`, `timeoutSeconds`, `enabled`; `startRun` inicia la ejecución automática al terminar
  (solo en la app, no en RigProbe). Lo ya abierto no se relanza; un fallo no detiene la secuencia; NUNCA cierra
  nada (cancelar solo deja de esperar y de lanzar). JSON roto = se muestra el error y no se sobrescribe.
  MSFS 2024 es de la Store: `shell:AppsFolder\Microsoft.Limitless_8wekyb3d8bbwe!App`, proceso
  `FlightSimulator2024` (arranca vía GameLaunchHelper), ✅ arranque verificado por el usuario (08/11/2026). DCS está en G: (el registro aún dice E:).
  VPC no necesita programa residente. OpenKneeboard: su carpeta de Program Files no tiene .exe, sin incluir.
  HapticSeat va en los dos hangares (copia publicada, ver `docs/HapticSeat.md`), con telemetría de IL-2, MSFS 2024 y DCS (✅ verificado con el AH-64D, efecto de rotor incluido, 09/11/2026).
  SimAppPro pide administrador: el Hangar lanza la tarea programada `RigControl\SimAppPro` (nivel elevado, sin
  disparadores, creada el 08/11/2026) con `schtasks /run` para que no salga el aviso de UAC. Si se reinstala en otra
  ruta, hay que recrear la tarea (crearla requiere elevación).
  Para verificar la interfaz sin robar el foco a DCS (se minimiza y se congela): ventana fuera de pantalla con
  `ShowActivated=false` + `RenderTargetBitmap`, en un proyecto aparte que referencie RigControl.
  Prioridad de CPU (10/11/2026, escenarios + ping real; ✅ verificada por el usuario con DCS y el launcher: queda en Por encima de lo normal): `priority` en
  cada paso (`idle`, `belowNormal`, `normal`, `aboveNormal`, `high`; sin tiempo real a propósito, y números
  rechazados), desplegable "Prioridad de CPU" en la pantalla. Se pone a todos los procesos con el nombre de
  `process` al aparecer, o al pasar por el paso si ya estaba abierto (no relanza). No se puede con los procesos
  elevados (SimAppPro: acceso denegado) ni sin `process`: el paso queda en aviso (en rojo, como los fallos) y la secuencia sigue.
  La prioridad se MANTIENE mientras el programa siga abierto (también acabada la secuencia; cada segundo se
  corrige; la app lo para al cerrarse o al abrir otro hangar, RigProbe espera o Ctrl+C) y hasta 60 s después de
  cerrarse. Motivo (10/11/2026): DCS.exe abre primero un launcher, se relanza (`--restarted`) al pulsar pantalla/VR
  y al arrancar fija él mismo su prioridad (edCore.dll llama a SetPriorityClass; reparte "render/IO cores" él
  solo): ponerla una vez no bastaba. Un cambio a mano también se corrige (para no tocarla: "Sin cambiar").
  Si aparece tras `timeoutSeconds`, también se le pone.
  `hangar X --dry` la muestra.
  Gestor de ventanas (11/11/2026; escenarios con ventanas falsas + una ventana real transparente sin activar
  en las pruebas; ✅ verificado por el usuario con los programas reales el 11/11/2026): `"window"` en cada paso (`state`
  normal/minimized/maximized, `x`/`y` y `width`/`height` por parejas, `topmost` true/false; lo que falta no se toca)
  y `"focus": true` (vale el último paso marcado). `WindowHost` (Core/Hangar, user32, en píxeles reales: DPI por
  monitor en el hilo) detrás de `IWindowHost`. Ventanas principales = visibles, sin dueño, no de herramientas, no
  ocultas por DWM. Se coloca cada ventana NUEVA al verla y ~3 s más (programas que se recolocan solos), nunca
  después (no pelear con lo hecho a mano); se buscan nuevas hasta 120 s tras la secuencia (DCS se relanza). También
  lo ya abierto. Posición fuera de todas las pantallas = no se mueve y aviso; elevados (SimAppPro) = aviso.
  Foco: al acabar la secuencia (o al aparecer su ventana, dentro del plazo) se trae al frente UNA vez la ventana más
  reciente del paso (AttachThreadInput + SetForegroundWindow, sin teclas); cancelar = nada. Pantalla: "Ventana",
  "Siempre encima", "Traer al frente al terminar" (uno por hangar) y "Colocar" con "Usar la posición actual".
  `RigProbe ventanas <proceso>` da las coordenadas para el JSON. El ejemplo del repo marca los simuladores con focus.
  Mods (11/11/2026; escenarios con uniones REALES en una carpeta temporal; ✅ verificado por el usuario con MSFS 2024 y
  la carpeta Community real el 11/11/2026: importar, conjuntos y hangar): `Core/Mods/` (`Junction`, `ModsFile`, `ModManager`) + pantalla Mods + `"modSet"` en
  cada hangar (se aplica antes de abrir nada; un fallo no para la secuencia). `%APPDATA%\RigControl\mods.json`
  (copia de `profiles/mods.json`, copiada el 11/11/2026): bibliotecas = `library` (carpeta con un mod por
  subcarpeta), `target` (donde los busca el simulador), `process` (abierto = no se cambia nada), `always`
  (activos en todo conjunto); conjuntos = nombre + mods por biblioteca (las que no salen no se tocan).
  Activar = UNIÓN de directorio (junction, FSCTL_SET_REPARSE_POINT; no necesita administrador; el modo
  desarrollador está desactivado, así que los symlinks sí lo necesitarían). Reglas: nunca se borra una carpeta de
  verdad, solo enlaces que apuntan a la biblioteca; lo suelto en el destino ("Foreign") no se toca salvo al
  importar (mover a la biblioteca, MISMA unidad = renombrar, y dejar el enlace: sigue activo). Biblioteca en
  `C:\RigControl\Mods\<biblioteca>` (decisión del usuario: misma unidad que Community). Bibliotecas: "MSFS 2024"
  (Community de la Store: `%LOCALAPPDATA%\Packages\Microsoft.Limitless_8wekyb3d8bbwe\LocalCache\Packages\Community`,
  35 mods sueltos ~100 GB el 11/11/2026; Community2024 vacía), "DCS aircraft" y "DCS tech" (Saved Games\DCS.openbeta;
  solo VAICOMPRO, "always"). Liveries de DCS sin incluir (van por avión: una biblioteca por avión si hace falta).
  Conjuntos de ejemplo "Canarias" y "Bush PNG": a revisar por el usuario. El usuario importa desde la app (Claude
  no mueve sus mods).
  Instantáneas (11/11/2026; escenarios en carpeta temporal + una manual real "inicial" de los tres grupos el
  11/11/2026, comprobada sin credenciales; ✅ restaurar verificado por el usuario con DCS el 11/11/2026): `Core/Snapshots/`
  (`SnapshotsFile`, `SnapshotStore`) + pantalla Instantáneas. `%APPDATA%\RigControl\snapshots.json` (copia de
  `profiles/snapshots.json`): grupos = `root`, `include` (relativos, sin ".."), `exclude` (comodines sobre nombre o
  ruta relativa; OJO: en `FileSystemName.MatchesSimpleExpression` "\" es escape, se compara con "/"), `process`;
  `keepAuto` = 10. Grupos (el usuario pidió "de todo"): DCS (Config + Scripts\Export.lua + Scripts\Hooks, sin
  authdata.bin ni network.vault; Scripts entero son 131 MB por DCS-BIOS), MSFS 2024 (UserCfg.opt,
  FlightSimulator2024.CFG, Cameras.CFG, EXE.xml, SimConnect.xml; los mandos de MSFS 2024 van en
  `SystemAppData\wgs`, guardado en la nube de Xbox con formato opaco: fuera a propósito) y RigControl (todo
  %APPDATA%\RigControl menos snapshots\, .bak, .tmp). Cada instantánea = .zip en `snapshots\<grupo>\` con
  manifiesto `rigcontrol-snapshot.json` (hash SHA-256 del contenido) y archivos bajo `files/`. No sigue uniones
  (mods). Al abrir un hangar (app y RigProbe), automática de TODOS los grupos solo si cambió el hash; se podan a
  10 automáticas, las manuales nunca. Restaurar: programa del grupo cerrado; antes, automática "antes de
  restaurar"; solo SOBRESCRIBE (lo nuevo se queda; decisión por defecto, el usuario no eligió); rutas con ".." en
  el .zip se rechazan. Crear sí se puede con el simulador abierto.
  ✅ Fase 5 completa.
- IL-2 Great Battles (22/11/2026, 4 etapas ✅, falta probarlo con IL-2 de verdad): instalado por Steam en `F:\SteamLibrary\steamapps\common\IL-2 Sturmovik
  Battle of Stalingrad` (appid 307960, `bin\game\Il-2.exe`, proceso `Il-2`); IL-2 Korea aparte en `E:\IL2Series`. Telemetría ya
  activa en `data\startup.cfg` (motiondevice + telemetrydevice, UDP 5678 a 127.255.255.255, la puso HapticSeat el 20/10).`startup.cfg`
  tiene `login`/`password` (vacíos el 22/11: se entra por Steam); ojo, entran en las instantáneas. IL-2 no admite órdenes externas: solo
  `key:`. Etapa 1 ✅ (hangar en simulación + instantánea de 11 archivos): hangar «IL-2 Great Battles» (los programas del de DCS +
  `steam://rungameid/307960`, aboveNormal, focus) y grupo de instantáneas «IL-2» (`data`: `input` + `startup.cfg`), en el repo y en
  %APPDATA% (copias `*.antes-de-il2`).
  Etapa 2 ✅ (escenarios con un IL-2 falso por UDP en `Il2Tests`; SIN probar aún con IL-2 de verdad): `Il2Telemetry` (Core/Bindings,
  copia propia del decodificador de HapticSeat, que sigue sin dependencias; socket con ReuseAddress, lectura sin bloquear en Tick).
  `SimKind.Il2`, `"sim": "il2"`, aviones `"il2:<trozo del nombre>"` (el nombre llega en el evento 0 SOLO al empezar la misión;
  con datos sin nombre se anuncia "il2:" = comodín de IL-2). Variables `I:` (sin unidades) en luces, `state` e ICP: GEAR[:n]
  (0 arriba..1 abajo; sin n = la rueda menos bajada), ON_GROUND, FLAPS, AIRBRAKE, RPM[:n], MANIFOLD[:n] (unidades sin verificar),
  IAS (km/h), IAS_KT, IAS_MPH, AGL (m), AGL_FT, ENGINES, PAUSED (`Il2Telemetry.Vars`). Pausa = paquetes sin indicadores (se mantienen
  los valores); 2 s sin datos = inactivo, 30 s = se descarta todo. Acciones en IL-2: solo `key:`. `RigProbe il2 [s]` (avión y todas
  las I: cada segundo) y `sim vars <perfil>` con las I:.
  Etapa 3 ✅ (editor comprobado fuera de pantalla con un perfil de IL-2): editor con sim «il2», sugerencias I: en luces y condiciones,
  campos {I:...} en «Insertar en la línea» del ICP, vista en vivo de luces/ICP con IL-2, «Usar el avión actual» (il2:nombre); Ejecución
  muestra «IL-2 (telemetría)» y el avión; Perfiles agrupa «IL-2». Sin hacer: generar con IA para IL-2 (podría leer las teclas de
  `data\input\current.actions`).
  Etapa 4 ✅ (escenarios sobre una copia de prueba en `GraphicsTests`; leído el real: 34 ajustes; SIN aplicar nada al real): perfiles
  gráficos de IL-2 (sim "il2") sobre `data\startup.cfg` (`Il2StartupFile`: "bloque.clave", solo claves existentes, conserva CRLF y
  tabuladores; `GraphicsManager.FindIl2Startup` busca en las bibliotecas de Steam de cada disco o en la instalación propia). Entra
  `graphics.*` menos los del equipo (adapter, resoluciones y ventana, mgpu) y los que IL-2 toma del visor (or_width, or_height, or_ipd);
  sin VR, también sin `or_*`. Aplicar solo con IL-2 cerrado (proceso `Il-2`). Sin reglas de VR para IL-2 aún (lo dice la revisión).
  Pantalla Gráficos y `RigProbe graficos actual|guardar il2`; el Hangar ya puede aplicar un perfil de IL-2 («graphicsProfile»).
  IL-2 Korea (`E:\IL2Series`) NO está incluido en nada de esto.
- LEDs WinWing (13/11/2026, ✅ cada LED identificado por el usuario con `winwing barrido`; sin Wireshark):
  `Core/WinWing/WinWingPanel.cs`. Output report de 14 B: `02 <módulo lo> <módulo hi> 00 00 03 49 <LED> <valor>
  00 00 00 00 00` (del driver hid-winwing de Linux, capturado de SimAppPro). Solo se envía la orden 0x49.
  El módulo NO siempre es el PID: tabla `PIDByName` dentro de `C:\Program Files (x86)\SimAppPro\resources\app.asar`
  (SimAppPro 1.17.13, Electron; grep -a). Módulos y LEDs: PTO 2 `BF05` (0 retroiluminación, 1 palanca del tren,
  4 master caution, 5 jettison, 6-10 estaciones CTR/LI/LO/RO/RI, 11 flaps, 12 tren morro, 13 flaps full,
  14 tren dcho., 15 tren izq., 16 flaps half, 17 gancho; 2, 3 y >17 nada); MFD izq./dcho. `BE0D` ("MFD1"; solo
  0 = retroiluminación); pedales `BEF0` (0 pedal izq., 1 pedal dcho.); acelerador `BE60` (0 retroiluminación,
  1 A-A, 2 A-G). `BF01`/`BF02` = empuñaduras F-15EX: en Linux su LED 0 es el MOTOR DE VIBRACIÓN (no barrer).
  ICP `BF06` (módulo = PID): output report de 64 B con la MISMA orden rellena con ceros (✅ 13/11/2026); 0 retroiluminación,
  1 retroiluminación de la pantalla (`icp:SCREEN_BACKLIGHT`; al soltarla vuelve a 255 como toda luz "...BACKLIGHT"); 2-5 nada.
  Pantalla del ICP (DED) ✅ 13/11/2026 (`Core/WinWing/IcpDisplay.cs` + `IcpFont.cs`, protocolo de DedSharp,
  github.com/broosa/DedSharp, MIT): 200x65 px de 1 bit, mismo report de 64 B `F0 <op> <secuencia> <longitud> <60 B>`
  (op 02 = paquete inicial, 00 = datos); órdenes `<BF06 4 B> <orden 4 B> <FFFF 4 B> 00 <longitud 4 B> <datos>`, 0x102 =
  memoria (4 ceros + 65 filas de 25 B, bit bajo = izquierda) y 0x103 = refresco. Texto en celdas de 8x13 = 25x5
  caracteres con la fuente de la DED (72 glifos, de ded_font.bmp de DedSharp; invertido = campo seleccionado). OJO: sin
  `icp:SCREEN_BACKLIGHT` encendida no se ve nada (el barrido la deja a 0). SimAppPro solo la escribe en misión con el
  F-16 de DCS (`mainsrc/ICP_LCD/F16_ICP.js`, list_indication(6)). `RigProbe winwing pantalla [prueba|fuente|borrar|
  texto "línea" ...]` (entre corchetes = invertido).
  Pantalla del ICP desde el perfil (13/11/2026, escenarios con pantalla falsa; ✅ verificado por el usuario con DCS y el AH-64D con `run ah64d`: radios, CMWS, KU y hora, "funciona a la perfección"): `"icp": ["línea",
  ...]` (máx. 5, se cortan a 25 caracteres), `IcpTemplate` + `IcpTextOutput` (en `RunSession`, junto a las luces). Texto
  tal cual, `[texto]` invertido, `{D:CONTROL}` (DCS-BIOS: TEXTO si el control tiene salida "string" -frecuencias,
  pantallas-, si no su valor entero), `{A:VAR, unidades}`/`{L:Var}` (MSFS), `{perfil}`, `{avion}`, `{hora}`;
  `{X|formato}` = número ("0.0"), hora ("HH:mm:ss") o recorte "desde..hasta" (base 1); "[[", "{{" = el carácter. Sin
  dato = en blanco. Sin "icp" no toca la pantalla; al quitarla o al salir la deja en blanco. Dibuja como mucho cada
  100 ms y solo escribe si cambia; reintento de apertura cada 5 s. `DcsControl` lee ahora también las salidas de texto
  (`TextAddress`/`TextLength`, `DcsBiosOutput.Find/ReadText`); `RigProbe dcs leer CONTROL` las muestra entre comillas.
  Textos del AH-64D en DCS-BIOS: `UHF_RADIO`, `VHF_AM_RADIO` (7), `FM1_RADIO`, `FM2_RADIO`, `HF_RADIO` (6),
  `PLT_KU_DISPLAY` (22), `PLT_EUFD_LINE1..14` (56), `PLT_CMWS_FLARE_COUNT`/`CHAFF_COUNT` (3). `ah64d.json` lleva 5
  líneas (radios, CMWS, KU y hora; copia previa `ah64d.json.antes-de-icp` en %APPDATA%). OJO: con el F-16 SimAppPro
  también escribe en ella. Editor (13/11/2026, comprobado fuera de pantalla con DCS abierto; ✅ verificado por el usuario en la app): pestaña "Pantalla ICP" con vista previa en vivo (verde sobre negro, invertido incluido; MSFS o DCS por `DcsBiosOutput.ReadForDisplay`, la misma lectura que la ejecución), 5 líneas con su error al lado, y "Insertar en la línea" (valores fijos + controles de DCS-BIOS del avión, primero los de texto) en el cursor de la última línea editada. Al guardar se quitan las líneas vacías del final. Pantalla Ejecución (13/11/2026, ✅ verificada por el usuario: muestra exactamente lo mismo que el ICP): tarjeta "Pantalla del ICP" (si el perfil activo tiene "icp") con lo escrito de verdad (`IcpTextOutput.Shown` -> `RunSession.IcpShown`, objeto nuevo solo al cambiar) y aviso si aún no se ha podido escribir en el ICP. Valor 0-255 (retroiluminación) o 0/1. SimAppPro también escribe en ellos.
  `RigProbe winwing` (lista), `winwing led <disp> <n> <valor> [--modulo XXXX]`, `winwing barrido <disp> [desde]
  [hasta]` (alias throttle, pedales, mfdl, mfdr, pto2 o PID), `winwing luces` (nombres para el perfil).
  Luces desde el perfil (13/11/2026, escenarios con WinWing falsos; ✅ verificado con DCS y el AH-64D el 13/11/2026:
  master caution de cabina -> PTO 2, pulsado con `dcs enviar PLT_INTL_MCAUTION_BTN 1/0`. Luces de jettison
  ✅ verificadas el 13/11/2026: `PLT_JETT_L_OUTBOARD_L` pasa a 1 al armar la estación, se ve en cabina y en el PTO 2.
  El "siempre 0" de la primera prueba era porque `dcs vigilar` solo vigilaba mandos con entrada, nunca las luces;
  ahora con filtro vigila también luces y salidas y enseña el valor inicial. OJO: DCS-BIOS da una luz por encendida
  si su argumento de cabina es >= 0,3 (`defineIndicatorLight`), una luz muy atenuada podría leerse 0): en `"lights"`,
  además de las del Bravo, `"alias:LUZ"` (`"pto2:MASTER_CAUTION": "D:PLT_MASTER_CAUTION_L"`), misma sintaxis de
  condiciones. `LightRule.WinWing` (Led = None) y `WinWingLightsOutput` (en `RunSession` junto a `BravoLightsOutput`,
  que ahora ignora las de WinWing: un perfil solo con luces WinWing no toca el Bravo). Solo escribe los LEDs que
  nombra el perfil y al cambiar (encendida = 255); al cambiar de perfil o salir suelta los que tocó (apagados; la
  retroiluminación vuelve a 255). Abre cada dispositivo al hacer falta, reintento cada 5 s. Pantalla Ejecución:
  tarjeta "Luces de WinWing" con las encendidas; editor: pestaña "Luces" con los nombres de WinWing.
  `ah64d.json` lleva master caution y las 4 estaciones de jettison (LO/LI/RI/RO) en el PTO 2 (copia del activo
  antes del cambio: `ah64d.json.antes-de-winwing` en %APPDATA%).
- Fase 4 (en curso, hecho sin el usuario el 01/11/2026; NADA de esto probado aún en vuelo):
  - Luces del Bravo desde MSFS: sección `"lights"` del perfil: nombre de `BravoLed` -> condición o
    lista (AND) sobre `A:VAR[, unidades]` o `L:Var` con `> >= < <= =`, rango `=a..b`, `!` niega;
    sin operador = distinto de 0 (`LightRules.cs`). `SimConnectOutput` pide esas variables con
    PERIOD_SIM_FRAME + FLAG_CHANGED (definiciones desde 10000) y guarda `Values`;
    `BravoLightsOutput` evalúa y escribe solo al cambiar. Si el perfil no tiene luces NO toca el
    Bravo (no pelear con otros programas). Funciona también en simulación (--dry).
    `c172.json` tiene 18 luces (AP, avisos con la batería conectada, tres verdes), ✅ verificadas
    en vuelo con MSFS 2024 (02/11/2026). En este C172 `ELECTRICAL MAIN BUS VOLTAGE` vale siempre 0:
    los avisos usan `ELECTRICAL MASTER BATTERY` y LOW VOLTS = `ELECTRICAL BATTERY LOAD` > 1 A.
    El AP se desconecta solo en tierra (normal). `RigProbe sim vars <perfil> [segundos]` muestra
    cada segundo los valores que llegan de las variables de luces (para diagnosticar).
    MUY IMPORTANTE: MSFS 2024 trae un perfil de controles propio para el Bravo (y el Yoke) que
    también actúa sobre los botones y escribe en sus luces. Si un botón está asignado en los dos,
    las órdenes de tipo interruptor se anulan (el AP se conectaba y desconectaba) y el trim va
    doble. El usuario quitó en MSFS las asignaciones de los botones del AP y del trim (02/11/2026);
    los ejes de las palancas siguen en MSFS. Ante un "se activa y se desactiva", mirar esto primero.
    Pantalla Ejecución: panel "Luces del Bravo" con las 28 luces y sus colores.
  - DCS-BIOS (`DcsBiosOutput`): escucha 239.255.50.10:5010 (multicast compartido) y manda órdenes
    de texto a 127.0.0.1:7778. Acción `D:CONTROL` = pulsador (1 al pulsar, 0 al soltar; toque = 0
    a los 50 ms), `D:CONTROL VALOR` (INC, DEC, TOGGLE, números). Avión en la dirección 0x0000
    (24 car.) -> `"aircraft": ["dcs:f-15e"]` en `run auto`. Probado con un DCS falso por UDP y ✅ verificado con DCS y el AH-64D (02/11/2026): avión detectado
    ("AH-64D_BLK_II"), órdenes D: (ANTICOL RED/OFF/WHT), estado leído, y perfil hecho con el editor
    (botones del colectivo VPC -> D:PLT_EXTL_ACOL_L_SW 2 / 1) activado solo en `run auto`. DCS-BIOS
    manda los cambios al momento pero repite el estado completo poco a poco (~16 s el AH-64D).
    `DcsBiosCatalog` lee las definiciones (sugerencias y descripciones en el editor).
    OJO, carpeta de DCS: DCS se ejecuta como **openbeta** (`G:\Eagle Dynamics\DCS World OpenBeta`,
    `dcs_variant.txt` = openbeta), así que la carpeta ACTIVA es `Saved Games\DCS.openbeta` (su
    dcs.log es el que se actualiza). `Saved Games\DCS` está en desuso (log de 2023). Comprobarlo
    siempre por la fecha de `Logs\dcs.log`.
    Export.lua activo (`DCS.openbeta\Scripts\Export.lua`): carga SimAppPro (`wwt\wwtExport.lua`,
    UDP 16535-16537) y MOZA (`MOZA\MOZA.lua`); los dos encadenan las funciones LuaExport* previas.
    Hooks: SimHub, bHaptics, PassthroughForge, OpenKneeboard. DCS-BIOS v0.11.8 (GitHub
    DCS-Skunkworks, 18/10/2026) va en `Scripts\DCS-BIOS` + la línea
    `dofile(lfs.writedir() .. [[Scripts\DCS-BIOS\BIOS.lua]])` al final (también encadena con pcall).
    Claude NO puede modificar Export.lua ni Scripts de DCS (lo bloquea el sistema de permisos): se
    le da al usuario el comando para que lo ejecute con "!". El 02/11/2026 se instaló primero por
    error en `Saved Games\DCS` (inactiva); limpiado el 22/11/2026: export.lua devuelto a su copia previa
    (solo diferían las 3 líneas de DCS-BIOS) y Scripts\DCS-BIOS borrado. Ese borrado sí lo permitió el sistema de permisos.
    Definiciones de controles: `Scripts\DCS-BIOS\doc\json\<avión>.json`. `RigProbe dcs [s]` escucha
    y muestra el avión; `RigProbe dcs enviar CONTROL [VALOR]` manda una orden.
  - Estado del simulador en condiciones y luces (03/11/2026, probado con escenarios y el DCS falso, y
    ✅ verificado con DCS y el AH-64D el 03/11/2026: b18 alterna ANTICOL OFF <-> WHT, 11 de 11): variables `D:CONTROL` (valor entero del control en la imagen de
    DCS-BIOS: dirección/máscara/desplazamiento de `DcsBiosCatalog`, sin unidades) valen en `"lights"`
    y en la nueva condición `{"state": "D:PLT_EXTL_ACOL_L_SW=1"}` (misma sintaxis que las luces;
    también `A:`/`L:` de MSFS). Se evalúa al pulsar, como el resto. Ejemplo: un botón que alterna
    = binding con `when: {state: ...=1}` + el mismo sin condición. Sin datos = NaN = no se cumple
    (también con `!` dentro del texto; OJO `{"not": {"state"}}` sin datos SÍ se cumple).
    Luces y condiciones comparten `WatchedVars`; `D:` en perfil de MSFS o `A:/L:` en uno de DCS =
    error. `DcsBiosOutput.Prepare/Fill` resuelve los D: con el avión de DCS cargado (o el primer
    `dcs:` del perfil) y avisa de los que no existen; `ActionDispatcher.Values` junta SimConnect +
    DCS-BIOS y el motor lo lee por `IActionSink.Values`. Editor: pieza "Estado del simulador" en
    las condiciones (NO = "!"), luces con sugerencias D: y vista en vivo también con DCS.
    `RigProbe sim vars <perfil>` muestra también los D:.
- Fase 3 (✅ completa). Acciones con prefijo, interpretadas al compilar (`Bindings/ActionSpec.cs`):
  `K:EVENTO[=entero]`, `B:INPUT_EVENT[=valor, 1 por defecto]`, `L:Var=valor`, `key:CTRL+SHIFT+G`;
  sin prefijo = solo se imprime (INFO en Conflict Guard). `ActionDispatcher` las reparte;
  `--dry` no envía nada.
  - Teclado (`KeyboardOutput`), ✅ verificado con el rig en el Bloc de notas (01/11/2026): SendInput
    por scancode, toque de 50 ms soltado en `Tick`, hold = tecla mantenida INICIO→FIN, cuenta de
    referencias por tecla, todo se suelta al salir. Va a la ventana con el foco.
    OJO: las apps en español localizan atajos (Bloc de notas: CTRL+A = Abrir, CTRL+E = Seleccionar
    todo). No es un fallo nuestro.
  - SimConnect (`SimConnectOutput`), ✅ verificado con MSFS 2024 (SunRise 12.2) y el UH-1H
    (01/11/2026): B: (batería, beacon, luz de aterrizaje), K:TOGGLE_NAV_LIGHTS y L: correctos.
    P/Invoke directo a la `SimConnect.dll` nativa del SDK de MSFS 2024 (`C:\MSFS 2024 SDK`, v1.8.1);
    el .csproj la copia a la salida (variable `MSFS2024_SDK` o ruta por defecto) y fuerza x64.
    No usar la DLL managed (es para .NET Framework) ni `D:\MSFS SDK` (SDK de 2020, sin B:/L:).
    Todo en el hilo del bucle: `Tick` conecta/reintenta cada 3 s y vacía `GetNextDispatch`.
    K: se registran al cargar el perfil; si MSFS rechaza el nombre, se avisa y no se vuelven a
    enviar. B: se enumeran por avión (hash) al conectar y al cambiar de avión. Avión cargado vía
    sistema "AircraftLoaded", ruta normalizada desde `simobjects\` (MSFS la da relativa o absoluta).
    `sim` muestra conexión y avión; `sim eventos [filtro]` lista los B: del avión cargado.
  - Cambio automático de perfil (`run auto`, `AutoProfileSource`), ✅ verificado UH-1H → C172
    (01/11/2026): lee todos los .json de `%APPDATA%\RigControl\profiles`; cada perfil declara
    `"aircraft": ["uh1h"]` (trozos de la ruta normalizada del aircraft.cfg, "*" = comodín). Gana el
    primero por nombre de archivo; si ninguno encaja, mandos sin bindings. Guardar cualquier perfil
    recarga la carpeta; un perfil roto mantiene su versión anterior. `run <perfil>` usa
    `FileProfileSource`. Ambos derivan de `ProfileSource` (el runner solo llama a `Poll`).
    Rutas vistas: UH-1H `simobjects\airplanes\microsoft_uh1h\...`, C172
    `simobjects\airplanes\asobo_c172sp_g1000\...` (233 B:).
  - Perfiles en `%APPDATA%\RigControl\profiles` (copias de `profiles/` del repo; editar en el repo
    y copiar): `c172.json` ✅ verificado en vuelo (01/11/2026): interruptores del Yoke → B: eléctricos
    y luces, magnetos `B:ENGINE_MAGNETO_1` OFF=0 R=1 L=2 BOTH=3 START=4, autopiloto del G1000 en el
    Bravo (`B:AS1000_AUTOPILOT_*_PFD`, HDG largo = sync, AP doble = `K:AUTOPILOT_OFF`), trim con la
    rueda del Bravo (b22 → `K:ELEV_TRIM_DN`, b23 → `K:ELEV_TRIM_UP`, un evento por clic).
    `uh1h-msfs.json` (B: de batería/luces; solo en el repo) y `uh1h.json` (UH-1H de DCS, el activo). `ah64d.json` (DCS, 03/11/2026): colectivo VPC completo
    (réplica del real, puesto del piloto): 61 bindings a `PLT_COLLECTIVE_*`, botones sacados de las
    asignaciones de DCS de abril de 2025 (`Config\Input\AH-64D_BLK_II_PLT\joystick\LEFT VPC Rotor
    TCS PLUS {8D807C20...}.diff.lua`; el archivo activo, `L-VPC ... {8D80CA40...}`, solo tiene ejes,
    así que DCS no asigna botones del colectivo: no hay órdenes dobles. Si el usuario vuelve a
    asignarlos en DCS, chocarán). Interruptores con muelle = press -> posición, release -> 1 (Off);
    pulsadores = hold. (b18 alternaba ANTICOL con `state`, verificado; se quitó porque b18 es el
    Cursor Display del colectivo real.) ✅ Probado en DCS (03/11/2026), muchos leyendo
    el estado de vuelta con `sim vars` y un perfil de capas "state" (las órdenes no se ven en
    cabina en frío): b3-b6, b8-b11, b14-b16, b18, b20, b23, b24, b26-b29, b31-b35, b37, b38,
    b40-b42, b44 (B/S=0, PLRT=2, FCR Scan C=0, estabilizador NU=0/ND=2, foco UD/LR, rueda de
    cola y Missile Advance 1->0; todos vuelven a Off=1), y con `dcs vigilar` b12, b17, b22, b39, b43.
    ✅ COLECTIVO COMPLETO VERIFICADO. FCR Scan S es b22 (las asignaciones viejas de DCS decían b2).
    CHOP funciona con la funda cerrada; el jettison (b35) envía bien, sin comprobar con la funda.
    PENDIENTE (03/11/2026, a seguir el 04/11): botones del colectivo que NO están en el perfil,
    vistos con `monitor` en un repaso completo: b7 (justo tras el hat FCR Mode), b19 (justo tras
    b7), b2 (tras el hat FCR Scan Size), b21 (varias veces, tras el hat Sight Select) y el eje Y
    (recorrido completo; DCS no lo tiene asignado, el colectivo es X). ✅ b7/b2/b21 = pulsar el
    centro de los hats FCR Mode / FCR Scan Size / Sight Select (confirmado el 04/11/2026); el real
    no los tiene: se dejan SIN ASIGNAR (decisión del usuario). Único control del colectivo sin
    botón en DCS-BIOS: PLT_COLLECTIVE_ALT_CURSOR_ENTER -> ✅ b19 (gatillo de la cabeza del
    colectivo), hold, verificado con `dcs vigilar` (04/11/2026). Perfil: 62 bindings. Eje Y = palanca de fricción
    del colectivo (frena la palanca físicamente); DCS no simula la fricción del colectivo del
    Apache (solo "Power Levers Friction" de las palancas de motor), así que se deja sin asignar.
    ✅ Todas las entradas del colectivo identificadas. Ejes en DCS (archivo activo): X = Collective,
    RX/RY = HOCAS Cursor Controller X/Y (la mini-palanca del cursor; va bien, no duplicar). OJO:
    el archivo activo es `LEFT VPC Rotor TCS PLUS {8D80CA40...11f0...}` (DCS lo reescribió el
    04/11/2026; el `L-VPC ...` de diciembre de 2025 es viejo); mismos ejes.
    Cíclico en el Moza MH16 (04/11/2026, ✅ verificado con `dcs vigilar` en DCS): 32 bindings
    `moza:` -> `PLT_CYCLIC_*` (perfil: 94). Mapa del MH16 (5 hats, todo en modo botones de Pit
    House): gatillo b1 primer tope / b6 a fondo (b1 sigue pulsado); b2 botón de arriba del todo;
    b5 lado derecho de la cabeza; hat de arriba b20 U, b21 R, b22 D, b23 L, centro b24 (diagonal =
    dos botones); hat del pulgar b28 U, b29 R, b30 D, b31 L (sin centro; en "Hat switch mode" de
    Pit House pasa a ser Hat 1 POV y desaparecen b28-b31); hat de debajo del pulgar b11 U, b12 R,
    b13 D, b14 L; hat central (debajo de b2) b7 U, b9 D, b8 R, b10 L (igual que el TMS del A-10C
    del usuario; verificado con George); hat de la izquierda b15 U,
    b16 R, b17 D, b18 L, centro b19; basculante b26 arriba / b25 abajo. Asignación: gatillo ->
    TRIGGER Half(1)/Full(2); hat del pulgar = Force Trim/Hold (b28 = R/Up lo tiene DCS asignado
    en `MOZA AB9 FFB Base {03447680...}.diff.lua`: NO duplicar), b30 D, b31 AT, b29 AL; hat de
    arriba = Weapons Action (G/A/R/M), centro = ATA Cage; hat de la izquierda = Symbology (U/D,
    centro = Depress) + RTS (L RADIO / R ICS); b5 = RTS Depress (solo acepta TOGGLE, sin salida:
    no se ve en `dcs vigilar`); b2 Flare; basculante Chaff / FMC Release. George (IA del CPG)
    asignado EN DCS por el usuario (04/11/2026, ✅ funciona; no está en DCS-BIOS y las teclas
    W/A/S/D chocarían): perfil de controles aparte "AH-64D George AI Helper"
    (`Config\Input\AH-64D_BLK_II_AI_Menu`, activo solo con el menú abierto) = hat central
    Up/Down/Left/Right + Hide b11; en el del piloto Show/Hide b11, Multifunctional Input (Center)
    b13, TADS Store Target b14. Libre en el Moza para el Apache: b12 (y b3, b4, que usa el A-10C). OJO: DCS-BIOS tiene al revés las etiquetas de WEAPON_LR (0 dice "M"
    pero en cabina es R = cohetes a la izquierda; 2 = misiles a la derecha), verificado en cabina.
    b1, b13, b25, b30, b36 no salieron con nada.
    Cortes de DCS-BIOS (investigado el 03/11/2026): con DCS a pantalla completa, al cambiar a otra
    ventana DCS se minimiza (dcs.log: "resize main window to [0, 0]") y sigue exportando; al
    VOLVER ("resize ... [3840, 2160]" + "ModelTimeQuantizer: ANTIFREEZE ENABLED") se congela y deja
    de exportar decenas de segundos. Coincide con los "sin datos" de la tarde (vistos a la vez por
    dos procesos). TAMBIÉN el menú de ESC (pausa): ✅ comprobado, corte de 9-11 s mientras se está en el menú. En vuelo normal no debería pasar. Desde entonces
    `DcsBiosOutput`: `IsActive` = datos de < 2 s (avisa "sin datos" una vez y "vuelven los datos
    tras N s"), `HasState` = < 30 s (`StaleMs`): mantiene avión y valores D: en cortes cortos; a los
    30 s descarta todo. Además cada dirección de la imagen vale solo cuando ha llegado (`_seen`):
    antes, al arrancar, los D: leían 0 durante el primer ciclo completo (~16-40 s) y no NaN. Las
    órdenes D: se envían igual durante un corte (DCS-BIOS las aplica al volver; sin comprobar).
    ✅ Verificado con DCS (03/11/2026): con ESC 11 s, los valores D: se mantienen todo el corte.
    MFD WinWing en el Apache: se quedan asignados en DCS (decisión del usuario, 03/11/2026; no
    duplicarlos en RigControl). Curioso: R4 da b48 en `monitor` en los DOS MFD, pero las
    asignaciones de DCS dicen R4 = b27 (izq.) / b26 (der.) y no tienen b48, y aun así R4 funciona
    en DCS. Hipótesis sin comprobar: SimAppPro hace la acción por su Export (wwtExport.lua), o la
    numeración de DCS no es la de DirectInput en estos MFD. `ejemplo-ga.json` = demo de funciones, sin "aircraft".
  - `"repeatMs"` en un hold con K:/B:/L: lo reenvía mientras se mantiene (`ActionDispatcher`, sin
    asignaciones). Probado con un simulador falso; ya no lo usa ningún perfil (el trim pasó a la rueda).
  - En pruebas que envían teclas, comprobar SIEMPRE que la ventana destino tiene el foco antes de enviar.
- Motor de bindings (fase 2, ✅ completa) en `Bindings/`: perfiles JSON en `%APPDATA%\RigControl\profiles`
  (ejemplo en `profiles/ejemplo-ga.json`), gestos press/release/short/long/hold/double/sequence,
  condiciones all/any/not + capas, Conflict Guard. `BindingEngine` es puro (tiempo inyectado) y
  probado con escenarios simulados. Las salidas reales (teclado, SimConnect) son la fase 3.
  Condiciones evaluadas al pulsar; los bindings condicionados que se cumplen tienen prioridad
  sobre los que no llevan condición. `run` verificado con el Bravo real (28/09/2026): short, long,
  double, secuencia y tren correctos.
- Recarga en caliente (01/11/2026, ✅ verificada con el rig): `run` vigila el JSON
  (FileSystemWatcher, espera 300 ms tras el último aviso) y lo recarga con `ProfileLoader.LoadAndCheck`
  (lo mismo que `check`). Si el nuevo tiene errores o duplicados, se mantiene el anterior. Al
  cambiar: `BindingEngine.EndHolds` cierra los hold activos, el estado actual se toma como base sin
  disparar nada, y `BindingRunner.Attach` reutiliza/abre/cierra dispositivos según el perfil nuevo
  (base para el cambio automático de perfil de la fase 3). Fase 2 completa.
- Zonas de eje (01/11/2026): `alias:z>90`, `alias:z<10`, `alias:z=40..60` (en %, ejes x y z rx ry rz
  s0 s1). Son entradas virtuales "pulsadas" mientras el eje está dentro, así que valen todos los
  gestos y las condiciones sin tocar `BindingEngine`. Histéresis (`axisHysteresis`, 2 % por defecto)
  en `AxisZone`: entrar exige meterse el margen dentro, salir basta con cruzar el borde (zonas
  contiguas nunca se solapan; los extremos 0/100 no llevan margen). Probado con escenarios
  simulados y ✅ verificado con el Bravo real (01/11/2026): `y>95`, `y<20` condicionado al tren
  arriba y b24, correctos y sin repeticiones. `monitor` muestra el % de cada eje.
- Para que el usuario vea la salida de `run`/`monitor` en directo, lanzarlo en una ventana propia
  (`Start-Process .\src\RigProbe\bin\Debug\net10.0\RigProbe.exe -ArgumentList run,<perfil>`); en
  segundo plano solo la ve Claude. Para la app WPF se puede verificar el aspecto con una captura de
  la ventana (GetWindowRect + CopyFromScreen) y leer la imagen.
- Ventana principal (17/11/2026, petición del usuario; ✅ comprobado moviendo, maximizando, cerrando y reabriendo): `WindowPlacement`
  guarda al cerrar posición/tamaño normal y si estaba maximizada en `%APPDATA%\RigControl\ventana.json` (Get/SetWindowPlacement, píxeles
  reales) y lo aplica en SourceInitialized; si ya no cae en ninguna pantalla (MonitorFromRect), sale centrada; minimizada = normal.
- App WPF, pantalla Dispositivos (antes «Monitor», renombrada el 22/11/2026) ✅ (01/11/2026): lista de dispositivos con punto de actividad, detalle
  con ejes (barra + % + valor bruto, solo los que existen según `GetObjects`), hats con flecha y
  botones que se iluminan; registro de cambios (pausable). Lee a ~60 Hz con un DispatcherTimer en
  el hilo de la interfaz usando `DeviceMonitor` (Core); se para mientras la pantalla está oculta.
  Fabricante y foto (22/11/2026, comprobado fuera de pantalla con los mandos reales): nombre con el fabricante delante
  (`Core/DeviceManufacturer`: tabla por VID -MOZA, WinWing, Virpil, Honeycomb...- o la cadena Manufacturer del USB; no
  se repite si el alias ya lo lleva) y, bajo los botones, la foto de «Fotos de los mandos» con sus marcadores encendidos
  en directo (botones; hats por dirección o enteros; ejes sin encender); «Fotos del mando…» abre esa ventana en el mando.
  Renombrar entradas (26/11/2026, escenarios en `DescribeTests` + pantalla comprobada fuera de pantalla con los mandos reales; SIN probar
  aún por el usuario): botón «Editar nombres» = un campo por eje, hat y botón (se guarda al salir del campo o con Intro, Esc deshace, vacío
  = sin nombre); pulsar un botón o mover un hat de CUALQUIER mando lo elige y lleva el foco a su campo. `DeviceCatalog.RenameInput` relee
  devices.json justo antes (no pisa lo editado a mano), añade el mando si no estaba (alias y nombres de fábrica, `GetOrAdd`) y guarda con
  temporal + renombrar. Fuera del modo: nombre junto a cada eje y hat, raya ámbar bajo los botones con nombre (nombre en el tooltip), y el
  registro de cambios lo añade entre paréntesis. Los nombres ya se usaban en Perfiles, editor, «Fotos de los mandos», hoja de mandos e IA
  (otras ventanas abiertas los ven al reabrirse). Nombres de fábrica (`DefaultInputs`) también para el Moza MH16 (28, por posición: el
  stick vale para jet y helo; sin b3/b4 ni ejes, sin identificar) y el colectivo VPC (43, rótulos del AH-64D + ejes X colectivo, Y
  fricción, RX/RY cursor); escritos en devices.json el 26/11/2026 con `RigProbe catalog` (copia `devices.json.antes-de-nombres`). App.xaml: claves de foco y selección de los TextBox de Fluent en verde (salían moradas).
- App WPF, pantalla Ejecución (01/11/2026): automático o perfil fijo, casilla Simulación (= --dry),
  Iniciar/Detener; tarjetas Simulador / Avión / Perfil activo; registro coloreado por nivel.
  Probado con UI Automation (simulación) y ✅ verificada por el usuario con MSFS y el rig
  (01/11/2026). Al cerrar la ventana se detiene la ejecución.
- App WPF, pantalla Perfiles (02/11/2026, solo lectura): lista de la carpeta con punto verde/rojo,
  pestañas Bindings (con buscador), Luces, Dispositivos (catálogo / conectado) y Conflict Guard;
  se actualiza al guardar. `ProfileInspector` (Core) = "check" sin log. Acciones descritas en
  español por `ActionDescriber` (o `"desc"` en el binding, que manda). Entradas con nombre
  desde `devices.json` → `"Inputs": { "b13": "ALT ON", "hat1": "...", "y": "Palanca 1" }` por
  dispositivo (`CatalogEntry.InputLabel`); el Yoke y el Bravo traen los de fábrica
  (`DeviceCatalog.DefaultInputs`, se rellenan al cargar si faltan). Nuevo perfil / Editar / Borrar.
- Editor gráfico de perfiles (02/11/2026, `ProfileEditorViewModel` + `BindingEditViewModel`,
  vista `ProfileEditorView`): nombre, sim, aviones ("Usar el avión actual" de MSFS o DCS), notas;
  bindings añadir/duplicar/borrar; entrada con "Capturar" (`InputCapture` en Core: primer
  botón/hat/eje que cambia tras 1 s; añade el dispositivo al perfil con alias corto si no estaba);
  gesto; acción por partes (destino + nombre + valor), con sugerencias de B: del avión cargado
  (SimConnect propio del editor) y K: frecuentes (`ActionDescriber.CommonSimEvents`), tecla
  capturada pulsándola; "desc"; repeatMs en hold. Valida en vivo (`ProfileInspector.Inspect` sobre
  el perfil en memoria). Guarda con `ProfileFile.Save` (.bak, temporal + renombrar, un binding por
  línea); los // comentarios se pierden: avisa antes de editar un perfil con comentarios.
  2.ª versión (02/11/2026): pestañas Bindings / Capas / Luces del Bravo.
  Condiciones (`ConditionEditViewModel`): ninguna, "todas" o "alguna" de piezas "se mantiene la
  entrada" (con captura) / "está activa la capa", cada una negable; una condición anidada más
  compleja se conserva tal cual (solo se puede quitar). Capas: crear, renombrar (se propaga a las
  condiciones), borrar (avisa si se usa). Luces (`LightEditViewModel`): luz + condiciones por
  partes (variable con sugerencias, unidades, operador, valor/rango, NO); texto libre si el del
  JSON no encaja; vista en vivo con MSFS (el editor compila solo las luces y llama a
  `SimConnectOutput.Prepare`: valor actual de cada condición y si la luz se encendería).
  Verificado: c172 y ejemplo-ga pasan por el editor y se guardan idénticos (bindings, capas,
  luces). Secuencias, tiempos e histéresis (22/11/2026, probado fuera de pantalla con ejemplo-ga: ida y vuelta
  idéntica): gesto «Secuencia» con su lista de pasos (capturar, quitar, «Añadir paso» = añade y captura; de una entrada a
  secuencia la entrada pasa a ser el paso 1 y al volver el paso 1 a la entrada); pestaña «Tiempos» (longMs, doubleMs,
  sequenceMs, axisHysteresis con coma o punto; errores del compilador al lado).
  Renombrar (22/11/2026, probado fuera de pantalla en carpeta temporal): campo de archivo junto al nombre (sin ".json",
  error en vivo si está vacío, con caracteres no válidos o ya existe); al guardar se escribe el nuevo y el viejo queda como
  .json.bak; solo mayúsculas = se renombra en su sitio; la foto propia de `aviones\` con el nombre viejo pasa al nuevo.
  Un `run` con perfil fijo sigue con el archivo viejo hasta reiniciarlo.
  `"notes"` en el perfil = notas libres (se ven en Perfiles). Lista agrupada por simulador (MSFS 2024 / DCS World / General).
- `"sim"` en el perfil (02/11/2026): "msfs", "dcs" o "general"; si falta se deduce de "aircraft"
  (`ProfileCompiler.ResolveSim`; mezclar aviones de los dos = error). En `run auto` solo se eligen
  perfiles del simulador del avión actual o generales (un "*" de MSFS no se activa en DCS).
  c172, uh1h y ejemplo-ga llevan "sim": "msfs".
- Bravo (verificado con `monitor`): HDG b1, NAV b2, APR b3, REV b4, ALT b5, VS b6, IAS b7, AP b8,
  tren arriba b31, tren abajo b32.
- Palancas del Bravo, de izquierda a derecha (verificado con `monitor` el 01/11/2026):
  1 = eje Y, 2 = X, 3 = RZ, 4 = RY, 5 = RX, 6 = Z. Abajo (hacia el piloto) = 0 %, arriba = 100 %.
  Al pasar del tope de abajo cada una da un botón mientras está ahí (¿reversa/corte?):
  1 b24, 2 b25, 3 b26, 4 b27, 5 b28, 6 b33 (ojo: la 6 no es b29). La 4 (RY) solo llegó a 0,9–98,3 %:
  no usar zonas más allá del 1 % / 98 % en ella. Rueda de trim ✅: un pulso de ~16 ms por clic,
  b22 = morro abajo, b23 = morro arriba. b21 y b34–b47 cambiaron de golpe una vez sin tocar nada a
  propósito (sin identificar).
- Yoke Alpha, ✅ mapeo COMPLETO (verificado con `monitor` el 01/11/2026):
  - Empuñadura izquierda, ✅ verificada el 01/11/2026: dos botones blancos sin etiqueta, b1 (el
    primero yendo de arriba abajo y de izquierda a derecha) y b2; hat1 de 4 direcciones (0/90/180/270°).
  - Dos basculantes verticales con retorno, también en la empuñadura izquierda: izquierdo
    b6 (arriba) / b5 (abajo); derecho b8 (arriba) / b7 (abajo). (El "b7 repetido" del 28/09 era
    el basculante derecho movido dos veces hacia abajo.)
  - Empuñadura derecha, ✅ verificada el 01/11/2026: dos botones sin etiqueta, b3 (el primero
    pulsado yendo de arriba abajo y de izquierda a derecha) y b4. Dos basculantes horizontales con
    retorno: izquierdo b9 (izquierda) / b10 (derecha); derecho b11 (izquierda) / b12 (derecha).
  - Interruptores de dos posiciones, ✅ verificados el 01/11/2026 (un botón por posición, siempre
    uno activo; arriba = ON = impar): ALT b13/b14, BAT b15/b16, BUS1 b17/b18, BUS2 b19/b20,
    BCN b21/b22, LAND b23/b24, TAXI b25/b26, NAV b27/b28, STROBE b29/b30 (ON/OFF).
  - Llave de magnetos, ✅ verificada el 01/11/2026: b31 OFF, b32 R, b33 L, b34 BOTH, b35 START
    (vuelve a BOTH por muelle). Al girar rápido hay ~30 ms entre posiciones sin ningún botón activo.
  - En `profiles/ejemplo-ga.json`, shift = yoke:b5 (basculante izquierdo abajo): mejor moverlo a
    un botón (b1–b4) si se va a mantener pulsado como modificador.
- DirectInput devuelve todo a cero en las primeras lecturas tras abrir; el estado real llega a los
  ~500 ms. `monitor` y `run` ignoran el primer segundo (`BindingRunner.WarmUpMs`).
- `monitor` y `run` funcionan sin consola interactiva (se pueden lanzar en segundo plano y leer su
  salida); en ese caso no se sale con ESC, hay que detener el proceso.
- `BravoLights.cs`: mapeo de bits de la comunidad, ✅ verificado contra las luces físicas con
  `bravo-test` (28/09/2026): las 28 luces coinciden con su nombre.

## Plan

1. ✅ Detección y visor de entradas; catálogo de dispositivos
2. ✅ Motor de bindings: pulsación corta, larga, mantenida, soltar, doble toque y secuencia;
   lógica condicional AND/OR (capas/modificadores); perfiles JSON que referencian claves de
   dispositivo; Conflict Guard (detectar bindings duplicados)
3. ✅ Salidas: SimConnect para MSFS 2024 (eventos K:, L:, A:, B:), detección del avión y cambio
   automático de perfil; teclado con SendInput como respaldo; hold con repetición (`repeatMs`).
   Escribir A: (22/11/2026, escenarios del parser y editor; ✅ verificado con MSFS 2024 y el Bonanza el 28/12/2026: flaps con `number` y `bool` escriben y se leen de vuelta, `TOTAL WEIGHT` avisa de solo lectura, nombre o unidades inválidos avisan y no envían; `AIRSPEED TRUE/INDICATED` no avisan y MSFS las recalcula, así que la lectura posterior no prueba nada; un solo aviso por variable y motivo): `A:NOMBRE[:índice][, unidades]=valor`
   (unidades "Number" por defecto, valor obligatorio; `ActionKind.AVar`, una definición por variable+unidades y
   SetDataOnSimObject como las L:). Solo cambian algo las "settable" del SDK; las excepciones 20/25/28 de una A: se
   explican (solo lectura, unidades). Editor: destino «MSFS (variable de simulación)» con sugerencias
   (`ActionDescriber.CommonSettableVars`). Probar con `RigProbe sim enviar "A:FLAPS HANDLE INDEX, number=2"`.
4. (en curso) DCS por UDP (Export.lua / DCS-BIOS), bidireccional; feedback a LEDs WinWing (requiere
   capturar el protocolo con Wireshark + USBPcap) y al Bravo. Hecho: luces del Bravo desde MSFS
   y cliente DCS-BIOS, ✅ verificado con DCS y el AH-64D (ver "Fase 4" arriba); luces y
   condiciones desde el estado de DCS (`D:`, ✅ verificado con el AH-64D); ✅ LEDs WinWing y pantalla del ICP.
5. ✅ App Hangar (lanzar apps en secuencia); prioridad de CPU por paso;
   ✅ gestor de ventanas; ✅ mods con uniones de directorio; ✅ instantáneas

Generar perfiles con IA (15/11/2026; escenarios sin API en `AiTests`, ventana comprobada fuera de pantalla;
clave del usuario guardada el 15/11/2026, vencimiento 90 días aprox.; ✅ primera prueba real con `RigProbe ia dcs:uh-1h`
"solo luces exteriores en el hat izquierdo del Moza": 20 s, 2 turnos, ~37 000 tokens de entrada casi todos de caché y
2 000 de salida (unos 0,15 $), borrador OK con NAV_LTS_SW/POS_LTS_SW/ANTICOLL_LTS_SW correctos y dudas bien señaladas;
✅ verificado por el usuario desde la app el 22/11/2026, "funciona perfectamente"): `Core/Ai/`.
`ProfileGenerator` (SDK oficial `Anthropic` 13.8.0, `claude-opus-5-5`, esfuerzo high, `fallbacks: "default"` con la beta
`server-side-fallback-2026-07-01`, caché automática del prompt): prompt de sistema fijo (`ProfileGuide`: formato
completo del perfil y reglas, p. ej. NO inventar qué hace un botón) + un mensaje con el catálogo de mandos (claves,
nombres de entradas, conectados), `%APPDATA%\RigControl\ia-notas.md` (mapas de botones que no están en el catálogo:
Bravo, MH16, colectivo...; copia de `profiles/ia-notas.md`, editable), TODOS los perfiles actuales tal cual (con sus
comentarios), las luces disponibles, los controles del avión (DCS-BIOS: nombre | categoría | descripción |
entradas | posiciones; MSFS: los B: del avión cargado, si MSFS está abierto, + K: frecuentes), un perfil de partida
opcional y lo que pide el usuario. ~30 000 tokens con el AH-64D (714 controles). Una herramienta, `validar_perfil`
(texto JSON): `ProfileGenerator.Validate` = compilar + Conflict Guard + nombres D:/B: contra el avión + claves de
dispositivo contra el catálogo; el modelo corrige hasta "OK" (máx. 10 turnos). El ÚLTIMO JSON validado es el
borrador (aunque tenga errores). Clave: `ApiKeyStore` (DPAPI, `%APPDATA%\RigControl\anthropic.key`; si no, la
variable ANTHROPIC_API_KEY). `SimSnapshot.Read` = avión cargado en DCS o MSFS (+ lista de B:).
Simulador elegido por el usuario (15/11/2026; antes se deducía del prefijo "dcs:" y un avión de DCS escrito sin él salía
como MSFS): desplegable DCS World / MSFS 2024 + avión con sugerencias (DCS: claves de `AircraftAliases.json` de DCS-BIOS,
`DcsBiosCatalog.AircraftNames`; MSFS: aviones de los perfiles de MSFS); "Usar el avión actual" y "Partir de" eligen también
el simulador. Herramienta `pedir_simulador` (motivo): si falta la lista de controles (B: de MSFS, que solo se leen con MSFS
abierto y el avión en cabina, o D: de un avión que DCS-BIOS no encuentra), la IA pide arrancar el simulador con ese avión;
la ventana enseña el aviso con "Ya está" / "Seguir sin él" (`ProfileGenerator.AskForSim`), y al confirmar se lee el
simulador (15 s) y se devuelve la lista (también vale para validar). Otro avión cargado = se le dice a la IA, que puede
pedirlo otra vez. RigProbe: Intro = ya está, "n" = sin él. Sin probar aún con la API.
App: botón "Generar con IA" en Perfiles -> ventana (`AiGenerateWindow`/`AiGenerateViewModel`): clave, simulador, avión ("Usar el
avión actual"), "Partir de" (nuevo o modificar un perfil), qué quieres; "Abrir en el editor" abre el borrador SIN
guardar (`ProfileEditorViewModel.MarkAsDraft`; nuevo = `profiles\<avión>.json` libre, modificar = el mismo archivo,
con .bak al guardar). RigProbe: `ia` (estado), `ia clave [borrar]`, `ia contexto <avión|actual> [texto]` (lo que se
enviaría, sin llamar a la API), `ia <avión|actual> "texto" [--base <perfil>]` -> borrador en
`%APPDATA%\RigControl\borradores\` (fuera de profiles\: `run auto` no lo carga). Coste aproximado: medio dólar por
generación con Opus 5.5 (sin medir aún).

Hoja de mandos (15/11/2026; escenarios en `SheetTests`, HTML y PDF reales del AH-64D con una foto falsa del Moza vistos con
captura de Edge, ventana de fotos comprobada fuera de pantalla; fotos reales de los 10 mandos puestas por el usuario): `Core/Sheets/`. `DeviceLayout` =
`%APPDATA%\RigControl\fotos\VVVV_PPPP.json` (una por modelo de mando, vale para todos los perfiles): `image` (archivo al lado)
+ `markers` parte -> {x, y} en fracciones 0..1; "hat1" sirve para todas sus direcciones y "y" para sus zonas. `ProfileSheet`:
por cada mando del perfil, foto con un número en cada entrada usada (gris en la tabla = sin colocar) + tabla Entrada / Gesto /
Qué hace ("desc" o descripción automática, condición, acción). Pulsar + soltar sin condición = una fila ("al soltar: Off");
secuencias = una fila por paso; entradas que solo son modificador (condiciones/capas) también salen. Luces e ICP al final.
HTML autocontenido (foto en base64) en `%APPDATA%\RigControl\hojas\<perfil>.html`; PDF A4 apaisado con Edge sin ventana
(`--headless --print-to-pdf`, carpeta de datos propia en %TEMP% para no chocar con Edge abierto). Perfil con errores = no se
hace. App: Perfiles -> "Fotos de los mandos" (`DeviceLayoutWindow`: mando, "Cargar foto…" = copia girada por el EXIF y
reducida a 1600 px en JPG, lista de entradas = con nombre en el catálogo + usadas en perfiles + colocadas, "Pulsar en el
mando" = `InputCapture`; clic en la foto coloca la elegida y pasa a la siguiente sin colocar, clic derecho quita; se guarda
solo) y, en el detalle del perfil, "Hoja de mandos" (abre el HTML) y "PDF".
Marcadores (07/12/2026): completos en Yoke, ICP y colectivo, casi en Bravo; PTO 2 completo (41; b2 «EXTRA BUTTON» = MASTER CAUTION / PUSH TO JETT,
b31 «HOOK PUSH» = la palanca del gancho), MFD (todos los botones del marco) y Moza (28, según el usuario: hat de arriba = negro de la izquierda, b2 = rojo, hat izquierdo
= negro central, hat central = negro de la derecha, hat del pulgar = cono del trim, hat bajo el pulgar = plateado de abajo, basculante =
plateado estriado, b3 = botón de la base; b5 no se ve en la foto). Foto del Moza recortada (`346E_1000.original.jpg` = la de antes). Sin
marcadores: acelerador y pedales. Corregido: en el PDF los números salían descolocados (el marco no encogía con la foto; `fit-content`).
Controles asignados en el propio DCS en la hoja (07/12/2026, escenarios en `SheetTests` + hoja real del AH-64D vista): `DcsInputFiles` lee
`Config\Input\<avión>[_PLT|_CPG|_AI_Menu]\joystick\<mando> {guid}.diff.lua` (solo lectura; mando = ProductName del catálogo, el archivo más
nuevo). Salen en azul con «DCS» + asiento (Piloto / Artillero (CPG) / Menú de George) y el nombre inglés de DCS; los mandos que solo se usan
en DCS van detrás («solo en DCS»); ⚠ si RigControl usa la misma entrada. Los .diff.lua solo guardan CAMBIOS sobre lo de serie: lo que
DCS trae asignado no sale (p. ej. los ejes del cíclico del Moza). Solo en la hoja, no en la pantalla Perfiles. Hoja abierta que se actualiza sola (✅ verificado por el usuario con DCS el 07/12/2026):
`SheetWatcher` (desde el botón «Hoja de mandos», mientras la app siga abierta) la rehace al cambiar el perfil, Config\Input, fotos o devices.json; la
página mira cada 2 s `<perfil>.version.js` (por <script>: en file:// no vale fetch) y se recarga si cambia. El PDF se hace en cada clic.
 Botones de los MFD WinWing en
anillo: b1-b9 izquierda (arriba a abajo), b10/11 GAIN, b12-b20 abajo (izq. a dcha.), b21/22 CONT, b23-b31 derecha (abajo a arriba), b32/33
SYM, b34-b42 arriba (dcha. a izq.); entre dos teclas hay un botón virtual. PTO 2 b22 (JETT) y b39 (freno) estaban
en DCS y en el perfil: quitados del perfil (07/12). Siguen dobles: colectivo b3-b6 (zoom del TADS en el CPG) y Moza b5 = George Show/Hide en DCS y RTS en el perfil (el menú de George va ahora en b11-b14, no en b7-b10).

Optimizador gráfico para VR, fase 1 = perfiles gráficos (15/11/2026; escenarios en `GraphicsTests` y prueba sobre COPIAS de los
archivos reales: solo cambian las líneas tocadas; pantalla comprobada fuera de pantalla; SIN aplicar aún nada a la configuración real).
Idea del usuario, parecida a github.com/Fox3Luck/DCS-Graphics-Optimizer (MIT; ese mide con una misión de prueba en el MONITOR y no
toca VR). Equipo: RTX 4090, i9-14900K, 64 GB; visor Pimax Dream Air desde el 23/11/2026 (antes Crystal Light; ver «Cambio de visor» abajo), runtime OpenXR de
Pimax (`PiOpenXR_64.json`); DCS y MSFS se vuelan siempre en VR. `Core/Graphics/`: `LuaOptionsFile` (options.lua de DCS editado en su
sitio: claves "graphics.AA", "VR.pixel_density"; solo literales simples; clave nueva al final de su tabla), `AutoexecFile`
(autoexec.cfg, conserva comentarios y el final sin salto), `UserCfgFile` (UserCfg.opt de MSFS, "GraphicsVR.Shadows.Size"; solo claves
existentes), `GraphicsManager` (Current/Diff/Apply/Capture/ApplyNamed; DCS = graphics.* + VR.* + autoexec.*; MSFS VR = Video.*VR +
GraphicsVR.*, monitor = el resto de Video (sin tarjeta/monitor/resolución) + Graphics.*; aplicar SOLO con el simulador cerrado,
procesos DCS / FlightSimulator2024, porque los dos reescriben su archivo al salir; copia `<archivo>.rigcontrol-<fecha>.bak`, 5 últimas;
0.660 = 0.66), `VrAdvisor` (reglas prudentes: maxFPS < refresco del visor, quad views apagado, eye gaze sin seguimiento ocular,
PD > 1, DOF/motion blur/lens effects, vsync; MSFS: DOF y motion blur en VR). `%APPDATA%\RigControl\graficos.json`: `headset`
(nombre, refreshHz 90, eyeTracking false) + perfiles (name, sim, vr, notes, settings clave -> valor tal cual en el archivo).
Hangar: `"graphicsProfile"` por hangar, se aplica tras los mods y antes de abrir nada (simulador abierto = lo dice y sigue).
App: pantalla Gráficos (revisión VR de lo actual, perfiles, guardar lo actual, qué cambiaría, Aplicar/Borrar, refresco del visor) y
desplegable «Gráficos» en Hangar. Configuración del usuario el 15/11/2026: DCS DLSS (Scaling 0.66, preset K en autoexec), quad views
ON, PD 1, maxFPS 90 (revisión VR: nada que señalar); MSFS VR DLSS Quality, Reflex, sin generación de fotogramas.
Fase 2a, medición automática de DCS (15/11/2026; escenarios con un DCS falso en `BenchTests`; SIN probar aún con DCS de verdad):
`RigProbe graficos medir [perfil] [--monitor]` y `graficos mediciones`. `DcsBenchmark` (mecanismo de DCS Graphics Optimizer, MIT:
`Core/Graphics/Bench/rigcontrol_bench.lua` adaptado de su hook + su misión `rigcontrol_bench.miz` del Caucaso, embebidos; aviso en
`THIRD-PARTY-NOTICES.md`): copia options.lua/autoexec.cfg (`*.rigcontrol-bench` + `Config\rigcontrol_bench_journal.txt`; un corte se
restaura en la siguiente), aplica el perfil si se pide (en monitor además sync=false y maxFPS=300; en VR tal cual, el ritmo lo marca
el visor), instala el script en `Scripts\Hooks` con clave aleatoria + la misión en `Missions` + `Config\rigcontrol_bench_directive.json`
(clave, caducidad 10 min, contraseña y puerto aleatorios, escenas ciudad/aeródromo/nubes de 25 s, asentamiento 20 s), arranca
`DCS.exe --no-launcher --force_enable_VR -w DCS.openbeta` (exe del paso del Hangar), el script abre la misión como servidor local
privado (127.0.0.1; necesita el inicio de sesión automático de DCS, `autologin = true`), mueve la cámara tras aviones de la IA y
apunta cada fotograma (`DCS.getRealTime` en `onSimulationFrame`), escribe `Config\rigcontrol_bench_result.json` y cierra DCS (si no,
se cierra a los 45 s; tiempo máximo 15 min). En VR exige "OpenXR: Creating swapchain for view" en dcs.log. Cifras (`FrameStats`):
FPS medios, 1 % bajo (percentil 99), mediana, tirones (> 2,5× la mediana) y "fuera de tiempo" (> 1,1× 1000/refresco). Se guarda en
`%APPDATA%\RigControl\mediciones\`. Siempre se restaura y se limpia; fallos con copia de dcs.log en `Config\rigcontrol-bench-failure.log`.
Lo lanza el usuario (Claude no puede escribir en Scripts de DCS). Visor encendido y despierto (sensor de proximidad).
App (15/11/2026, comprobada fuera de pantalla): pantalla Gráficos, pestaña «Medir FPS en DCS» (ajustes actuales o un perfil de DCS, VR o
monitor, Medir/Cancelar con confirmación, progreso en vivo y tabla de mediciones; cerrar la app a mitad cancela = cierra DCS y restaura).
OJO WPF: el desplegable va por SelectedIndex y sin vaciar la lista (vaciarla y rellenarla lo dejaba en blanco).
Primera medición real (15/11/2026, ✅ funciona: 3:35 min, 5326 fotogramas): DCS en VR a 71 FPS de media, 1 % bajo 65,6, mediana 14,1 ms,
casi sin tirones. El visor estaba a 72 Hz (Pimax Play, `fps_target` 72 en el registro de PiService), no a 90: DCS LLEGA a 72. Registro de
Pimax (`%LOCALAPPDATA%\Pimax\PiService\Log`, línea "Performance body to send" al cerrar cada sesión): Smart Smoothing activo
(`runtime_dbg_asw_enable` 1), resolución 4242x5102 por ojo, GPU > 80 % el 40 % del tiempo, quad views con periferia 0,09.
Optimizador VR (15/11/2026; escenarios con un DCS falso en `OptimizerTests`; SIN probar aún con DCS): `VrOptimizer` +
`DcsSettingsCatalog` (niveles, calidad y coste previsto de dcstune/data/settings.json, MIT; solo ajustes que DCS cambia sin reiniciar:
sombras, sombras de objetos del terreno, nubes, visibilidad, agua, SSAO, SSLR, SSS, bosques, hierba). En VR el visor marca el ritmo: si
llega, todos los fotogramas tardan 1000/refresco haya margen o no, así que hay que PROBAR. Arranque 1 = actual + cada ajuste un nivel
arriba (4, por calidad/coste) y abajo (3, por FPS/calidad), cada prueba con todos los demás a su valor actual (el script los aplica con
optionsEditor y repite la misión: `MeasureTrials`, "trials" de la directiva, escenas de 10 s, asentamiento 10 s). "Llega" = ≤ 2 % fuera
de tiempo y 1 % bajo ≥ 90 % del refresco. Arranque 2 = combinaciones de lo que valió (subir: la mayor que llega; bajar: la menor). El
refresco se detecta (`PimaxInfo.DetectRefresh`: Pimax si es de esa sesión; si no, mediana a < 4 % de 72/90/120 Hz o de su mitad, que es
lo que fija Smart Smoothing al no llegar). Resultado: perfil nuevo «Óptimo VR <Hz> Hz (fecha)» en graficos.json SIN aplicar + consejos
(texturas y DLSS no se prueban sin reiniciar; Smart Smoothing; GPU al límite; probar 90 Hz si sobra). `RigProbe graficos optimizar` y
botón «Optimizar en VR» en la pestaña de medición.
Primera prueba real del optimizador (17/11/2026, NO VALE): la pantalla del visor se apagó a las 19:27:54 (sensor de proximidad, nadie
lo llevaba puesto; PiService: "HMD screen state changed to false") a mitad de la medición previa y siguió apagada todo el optimizador:
DCS a ~7 FPS (103 fotogramas por escena de 14 s) en las 8 pruebas, sesión OpenXR solo en VISIBLE (OJO: con Pimax nunca pasa a
FOCUSED, tampoco en una medición buena: no sirve para detectarlo). De la medición de las 19:26 solo vale «ciudad» (72 FPS); los 36 de
aeródromo/nubes son del apagón. Desde entonces: `PimaxInfo.ScreenOff` (pantalla apagada > 10 s durante la medición = error) y, sin
Pimax, mediana > 40 ms en VR (< 25 FPS) = error; la nota «Sin cambios» distingue ya «llega» de «no llega».
Medición de las 19:53 (17/11/2026, visor ya a 90 Hz en Pimax Play): ciudad 86 FPS, aeródromo y nubes 45 (mitad) = a 90 Hz NO llega
(a 72 sí, 15/11). Salió "120 Hz" por dos fallos, corregidos: Pimax escribe "Performance body" en el MISMO segundo en que se cierra
DCS (se leía antes: ahora `PimaxInfo.WaitSession` espera hasta 15 s) y la mediana conjunta de escenas a 90 y a 45 caía en 17 ms
(= mitad de 120): ahora `DetectRefresh` cuenta fotogramas a < 6 % de cada periodo o su doble y gana el que reúna la mitad o más.
Optimizador a 90 Hz (17/11/2026 20:00, visor encendido todo el rato): NO CONCLUYENTE. Smart Smoothing fijó DCS a 45 FPS en las 8
pruebas (450 fotogramas exactos por escena de 10 s; Pimax: mediana 44,75, 99 % < 50 FPS, GPU 55 % de media), así que todas salen
iguales. Desde entonces `VrOptimizer.LockedAtHalf`: si todas quedan a la mitad, nota «NO CONCLUYENTE» y ningún cambio. Para optimizar
en un refresco al que DCS no llega hay que DESACTIVAR Smart Smoothing en Pimax Play durante la prueba (y reactivarlo después).
Optimizador a 72 Hz sin Smart Smoothing (17/11/2026 20:29, ✅ válido): ciudad y nubes a 72 en todas las pruebas; el aeródromo es el
cuello de botella (60,6 FPS la actual, también ~60 a 90 Hz: el coste por fotograma no depende del refresco); subidas 57-59, bajadas
solas como mucho 63,4 (bosques 0,7), nubes un nivel 63,0, hierba 1000 61,7. Desde entonces, si no llega y ninguna bajada sola llega:
2.º arranque con bajadas ACUMULADAS (primero las que mejoran algo, `Helps`, de más a menos; después hasta `MaxExtraDowns` = 3 aún sin
probar, por puntuación; hasta `MaxCombos` = 6); gana la más pequeña que llega o, si ninguna, la más pequeña a < 1 % de la mejor si
mejora la media ≥ 5 % (nota «aún NO llega»). Sin cambios = SIN perfil (`OptimizeReport.Profile` null; antes se guardaba una copia de lo
actual). Usuario: visor a 72 Hz con Smart Smoothing (17/11/2026). Ojo: sin registro de Pimax, 60 FPS justos se confunden con la mitad
de 120 Hz (el refresco sale del resumen de Pimax).
Optimizador con combinaciones (17/11/2026 20:57, ✅ válido, 72 Hz sin Smart Smoothing): aeródromo actual 61,1; solas: bosques 63,7,
nubes 62,8, hierba 61,9; juntas (2.º arranque): bosques+nubes 57,9 (!), +hierba 59,1, +sombras terreno planas 62,6, +sombras medias
62,3, +SSS no 64,1. Ni bajando 6 ajustes a la vez pasa de ~64: el ruido entre pruebas (±3 FPS) es tan grande como el efecto, y el
aeródromo no depende de estos ajustes (muy probablemente CPU: muchos aviones de la IA en la escena; GPU 73 % de media). Sin perfil
(mejora < 5 %): correcto. Siguiente: medir en vuelos reales antes de tocar nada más; el umbral de `Helps` (1 %) está por debajo del ruido.
Vuelos en VR (17/11/2026, opción A elegida por el usuario frente a un registrador en DCS; escenarios en `VrSessionTests`, pestaña comprobada
fuera de pantalla con los datos reales): `Core/Graphics/VrSessions.cs` lee TODAS las líneas "Performance body to send" de PiService (Pimax
guarda unas 8 semanas: 28 archivos, 23 sesiones desde el 22/09/2026): inicio/fin (el fin viene como "18:33M:52S"), juego (`client_process`
DCS / FlightSimulator2024), refresco, Smart Smoothing, FPS medios/mediana/1 %/5 % (muestreo a 1 Hz; cuenta los segundos a 0 de menús y
cargas: la mediana manda), tramos <50/50-70/70-90/>90, GPU y CPU. Misión de DCS = líneas "loading mission from:" de dcs.log y dcs.log.old
dentro de la sesión (solo las 2 últimas ejecuciones de DCS). Historial propio `%APPDATA%\RigControl\sesiones-vr.json` (Pimax borra lo viejo;
la misión se conserva). Veredicto: llega / casi siempre / el X % del tiempo / a la mitad (Smart Smoothing) / no llega / sin imagen / corta.
`DcsBenchmark` guarda su sesión en el historial al terminar (WaitSession + Refresh, solo si existe la carpeta de Pimax) para que salga
como «Medición de RigControl»; las de 15/11 16:40 y 16:56 y 17/11 19:26-21:07 se marcaron a mano. App: pestaña «Vuelos en VR» en
Gráficos (carga al abrirla; «Solo vuelos» oculta cortas, sin imagen y mediciones). Datos: en sep./oct. a 90 Hz sin SS los vuelos de DCS
iban a 72-75 FPS de mediana (5 % bajo 57-64); 10/11 y 15/11 (72 Hz con SS) a 36 casi siempre; MSFS 06/10 a 41 FPS a 90 Hz.
Pimax Play 2.0.5.376 (actualizado el 18/11/2026) BORRÓ todos sus registros viejos (solo queda el del día) y cambió la
configuración: el vuelo del 18/11 18:43 (64 min, DCS, 90 Hz con SS) fue SIN quad views en el runtime (dcs.log: "Available View
Configuration Types: (1)", swapchain 4408x5216 por ojo entero; Pimax: `runtime_enable_openxr_quadviews_fr` 0, foveated 0) aunque
DCS tenga `openxr_quadView = true`: 44 FPS de mediana (5 % bajo 38,7), GPU 96 %, ni siquiera 45 fijos. Gracias al historial propio
no se perdió nada. Desde entonces cada sesión guarda `QuadViews`/`Foveated` (columna «Pimax»: QV / FFR / estéreo; «?» = sesión
anterior al cambio). A las 20:00 el `profile.json` de Pimax (`%LOCALAPPDATA%\Pimax\runtime`) ya volvía a tener quad views 1 (nivel 2),
foveated 1 y `pixels_per_display_pixel_rate` 1,14 (SIN medir aún). El 17/11 21:33 (72 Hz sin SS, misma configuración de DCS que
los días anteriores) el vuelo real iba a 47 FPS con la GPU al 96 %: en vuelo real DCS no llega a 72 (con SS queda fijo a 36). Durante
el vuelo del 18/11 el usuario pasó DLSS de Quality (1) a Balanced (2).
Vuelo del 18/11 20:16 (32 min, DCS, tras reajustar Pimax): CON quad views (dcs.log: 4 vistas, centro 2980x3172, periferia
1544x1828), 72 Hz con SS: 36 FPS fijos todo el rato (5 % bajo 35,9), GPU 63 % = hay margen, pero SS lo tapa. Frente a antes de
la actualización: resolución de Pimax mayor (4750x5714 por ojo, ~25 % más píxeles que 4242x5102; `pixels_per_display_pixel_rate`
1,12) y DLSS en Balanced (2) en vez de Quality (1).
PENDIENTE PARA EL 19/11/2026 (recomendación dada al usuario): un vuelo igual con Smart Smoothing DESACTIVADO en Pimax Play para ver
los FPS reales con QV (el 17/11, sin SS y sin QV registrado, daba 47 FPS con GPU 96 %). Con esa cifra decidir: bajar la resolución de
Pimax a 1,0, volver a DLSS Quality, o quedarse a 72 Hz con SS. Analizar con `RigProbe graficos vuelos` + dcs.log (vistas y swapchains).
Cambio de visor (24/11/2026, petición del usuario; escenarios en `GraphicsTests`/`OptimizerTests`/`VrSessionTests`): Pimax Dream Air
(PiService: "HMD connected: Pimax K11, product name: Pimax Dream Air"; micro-OLED 3840x3552 por ojo, 72 y 90 Hz, seguimiento ocular Tobii,
calibrado el 24/11; render de Pimax 5082x4168 por ojo con `pixels_per_display_pixel_rate` 1). Antes Crystal Light (72/90/120 Hz, sin
seguimiento ocular). `HeadsetModels` (Core/Graphics/GraphicsProfiles.cs: Dream Air, Crystal Light, Crystal, Crystal Super) da refrescos y
seguimiento ocular por nombre; `HeadsetInfo.RefreshRates`/`SetModel` (al cambiar, conserva el refresco si el nuevo lo admite). Por defecto =
Dream Air, 90 Hz, con seguimiento ocular. `PimaxInfo.ConnectedHeadset` = último "HMD connected" de PiService: la pantalla Gráficos enseña
«Usar <visor>» si no coincide con graficos.json; `RigProbe graficos visor [nombre] [hz]`. `DetectRefresh` solo prueba los refrescos del
visor (`DcsBenchmark.Headset`: sin 120 Hz, 60 FPS ya no es "la mitad de 120"); el optimizador solo sugiere subir a un refresco que exista.
`VrAdvisor` con seguimiento ocular: quad views sin «Eye gaze» = consejo (foveado dinámico); DCS ya tiene `openxr_eyeGaze` y `openxr_quadView`
a true. Cada sesión de «Vuelos en VR» guarda `Headset` (último "HMD connected" del mismo archivo de PiService); las 24 del historial
anteriores al 23/11 se marcaron a mano «Pimax Crystal Light» (copias `*.antes-de-dream-air` de graficos.json y sesiones-vr.json).
graficos.json del usuario: Dream Air, 90 Hz. Primer vuelo con ella (23/11 18:01, DCS, 90 Hz con SS, QV): 45 FPS fijos, GPU 88 %.
Vistas reales de DCS (07/12/2026, escenarios en `VrSessionTests` + vuelo real): `VrSession.DcsViews` = tamaños de «Creating swapchain for
view» de dcs.log (4 = quad views: 0/1 periferia, 2/3 centro) y mandan sobre la configuración de Pimax (`Rendering`; «FFR?»/«estéreo?» =
DCS sin dcs.log que lo confirme). dcs.log va en UTC: se pasa a hora local. DCS se relanza al arrancar y gasta sus dos registros, así que
al abrir un hangar (app y RigProbe) se llama a `VrSessions.TryRefresh` antes de lanzar nada. Vuelo del 07/12 (70 min, 90 Hz con SS, Pimax
a 0,9 y con SUS quad views apagados, DLSS Balanced): DCS pintó 4 vistas (centro 2056x1652, periferia 1636x1316), 45 FPS fijos, GPU 63 %.
Esos quad views los da la capa OpenXR VectorXR (`C:\Program Files\VectorXR`; la instaló el usuario para eso, confirmado el 07/12). 24/11 sin SS: 67 FPS, GPU 94 %.
VectorXR 0.21 (`%LOCALAPPDATA%\VectorXR`: `config\settings.json`, `config\turbo-metrics.json` = FPS por sesión, `logs\`; solo lectura): foveado por
seguimiento ocular (funciona en todos los fotogramas), centro 40 % a escala 1,1, periferia 0,35, 32 % de los píxeles; Turbo activo, framegen no.
El 07/12 DCS pasó esperando 10,9 de cada 22,2 ms. El FFR de Pimax sigue activo a la vez (posible doble foveado, sin probar a quitarlo).
OJO: los 45 FPS del 06/12 y 07/12 (11:47) los fijaba el bloqueo a la mitad de Pimax Play (`runtime_dbg_force_framerate_divide_by` 2 en el
resumen de PiService; `VrSession.HalfLock`, «½» en la columna Visor), no falta de potencia.
Vuelo del 07/12 13:30 (58 min, 90 Hz, SIN SS ni bloqueo, lo demás igual): Pimax 89,8 de mediana, pero con Turbo de VectorXR esa cifra es
optimista: fotogramas reales de DCS (turbo-metrics) 85,9 de media, p99 17 ms; primeros 8 min a 68-88, desde 13:47 casi siempre 88-90
con bajadas a 75-82; GPU 86 % (> 80 % el 91 % del tiempo) = sin margen para subir resolución a 90 Hz. ✅ El usuario lo notó fluido: DCS se queda así (90 Hz sin SS ni bloqueo).
Columna «Reales» (`RealFps`/`RealP99Ms`, `WithVectorXr`): sale de turbo-metrics.json, se guarda en el historial y cuenta en el veredicto.
MSFS en VR (07/12/2026): perfil «MSFS VR 45 FPS» (nubes 3→2, LoD del terreno 3→2, sombras de contacto 2→1; DLSS Quality)
en el hangar «MSFS 2024»; objetivo 45 FPS firmes CON SS y bloqueo a la mitad en Pimax Play (al revés que DCS). Antes: 38-45 FPS, GPU
95-97 %, con Pimax a 1,0 (ahora 0,9). Lo de antes, en «MSFS VR anterior (07-12)». Si no llega: DLSS Balanced.
Vuelo de MSFS del 07/12 14:40 (36 min, perfil aplicado, pero SIN SS ni bloqueo): 54 FPS de mediana (5 % bajo 48,6), 50,9 reales (p99 29,5 ms),
GPU 98 %. VectorXR también entra en MSFS: Turbo sí, quad views NO (solo D3D11; MSFS va en D3D12, ojo entero 4672x3752). OJO: VectorXR avisa
de que Turbo puede impedir la reproyección del runtime (Smart Smoothing): para MSFS a 45 con SS, quitar Turbo (sin probar). ✅ El usuario lo vio fluido: MSFS se queda así, con Pimax y VectorXR igual que en DCS (sin SS ni bloqueo).
Siguiente: probarlo de verdad; luego `graficos optimizar` (varias configuraciones en un solo arranque con los "trials" del script) y
medir en vuelos reales (y MSFS por SimConnect).

Voz con VoiceAttack (14/12/2026; escenarios en `VoiceTests` con tubería real e instalación en carpeta temporal; complemento probado dentro de
.NET Framework con un VoiceAttack falso contra RigProbe; pantallas comprobadas fuera de pantalla; ✅ verificado por el usuario con
VoiceAttack 1.16 el 14/12/2026: instalar, importar el perfil, conectar y «abre la puerta» del AH-64D, que abre la puerta. El complemento solo
conecta con la ejecución INICIADA, no basta con tener la app abierta). Decisiones del usuario: las frases van en los perfiles de RigControl, y VAICOM ya no lo usa
(se ignora, sin desinstalar nada). `"voice"` en el perfil: `{"say": "tren arriba; [sube;recoge] el tren", "action": "K:GEAR_UP", "reply": "Tren
arriba", "when": ..., "desc": ...}`; sintaxis de frases de VoiceAttack (`VoicePhrases`: `;` alternativas, `[a;b]`, `[a;]` opcional, `[1..9]`;
sin `{}` ni `*`; máx. 1000). Acción como en un binding (toque) y/o respuesta hablada con los valores del ICP. La misma "say" con otra condición
= alternar; dos órdenes que comparten una frase = error. Si la acción no sale, contesta «No se ha podido enviar» en vez de confirmar. Acción
`voz:escuchar` = botón para hablar (hold; con otro gesto alterna; con uno en hold, empieza sin escuchar).
Cómo va: `VapFile` genera un perfil de VoiceAttack por perfil con voz («RigControl - <nombre>», confianza mínima 50 %) cuyas órdenes solo llaman al
complemento con la clave de la frase; el complemento la pasa por la tubería `\\.\pipe\RigControl.Voz` (RigControl = servidor, porque
VoiceAttack suele ir elevado; solo el mismo usuario) y decide `BindingEngine.Say`. Por eso cambiar acciones, condiciones o respuestas NO
obliga a reinstalar; cambiar frases o el nombre del perfil SÍ (huella en AuthorTag1: avisa si está anticuado). Al cambiar de perfil RigControl
pide a VoiceAttack el suyo. El complemento solo entiende cambiar de perfil, hablar (voz española de Windows), escuchar y registro.
Instalar (`VoiceAttackInstall`): copia la DLL a `C:\Program Files\VoiceAttack\Apps\RigControl` y `RigControl.vax` a `Apps\Import`
(VoiceAttack lo importa AL ARRANCAR), relanzándose elevado con `--instalar-voz` (app y RigProbe); también deja los .vap en
`%APPDATA%\RigControl\voz`. No cierra VoiceAttack ni toca sus opciones. VoiceAttack 1.16 (los complementos de la 2 son otros), opción
«Run as administrator» activa: puede pedir UAC al abrirlo desde el Hangar (no hace falta para RigControl).
App: pantalla Voz (estado, instalar, añadir el paso a los hangares antes del simulador), pestaña «Voz» en el editor y en Perfiles, tarjeta en
Ejecución (conexión, última frase, avisos); también en la hoja de mandos y en la generación con IA. En IL-2 la voz solo puede enviar `key:`.

Listas de acciones (14/12/2026, petición del usuario; escenarios en `VoiceTests`, editor comprobado fuera de pantalla; ✅ la de «abre la puerta»,
dos acciones con espera, usada por el usuario el 14/12/2026; en botones, sin probar): `"actions": ["D:BATT 1", "espera:500", "D:APU 1"]` en lugar de `"action"`, en botones (todos los gestos menos hold) y en voz, sin
límite de acciones. Entre dos acciones siempre 100 ms (`MacroStep.GapMs`: un toque dura 50 y dos teclas seguidas se mezclarían); `espera:ms`
(1..30000) añade más. Las ejecuta `ActionDispatcher` desde Tick (hasta 8 listas a la vez): si un paso falla sigue con los demás y avisa; repetirla
a medias no la reinicia; cambiar o recargar el perfil la corta. En voz contesta al TERMINAR («ha fallado 1 acción de 5» si algo no salió; a
medias, «Ya está en marcha»). Las condiciones se miran solo al empezar. Editor: lista con ↑ ↓ ✕, «＋ Otra acción» y «＋ Espera»
(`ActionListViewModel`, común a botones y voz); el panel edita la elegida. `CompiledProfile.AllActions()` = todo lo que hay que registrar
en SimConnect (antes solo los botones: un K:/L:/A: que solo estuviera en la voz no se habría enviado).

Frases del AH-64D (14/12/2026): 42 órdenes en `ah64d.json` (activo y repo; copia previa `ah64d.json.antes-de-voz`): puertas (✅, del usuario),
batería, APU, luces, rueda de cola, limpiaparabrisas, visión nocturna, avisos, CMWS, radios y consultas. Las 40 nuevas, solo validadas contra
DCS-BIOS, SIN probar en DCS. Fuera a propósito: motores, extintores, jettison, zeroize y armado maestro. Las frecuencias se dicen en dos
trozos («127 coma 500»): con el punto la voz española leería 127500. APU y rueda de cola son pulsadores que alternan: miran su luz antes.

Pulsaciones largas (14/12/2026; escenarios en `VoiceTests`, tecla real F24 a 700 ms comprobada; SIN probar en DCS): `key:W@700` mantiene la tecla
esos ms (50..10000) en botones (menos hold) y voz; en una lista, el paso siguiente espera a que se suelte. Editor: campo «Valor» de la tecla.
Frases de George (14/12/2026, SIN probar en DCS): 12 en `ah64d.json` (copia `ah64d.json.antes-de-george`), con las teclas de serie del menú
(LCTRL+V muestra/oculta; W/S/A/D solo actúan sobre George con el menú abierto; > 0,5 s = pulsación larga) y la condición `D:SEAT_POSITION=0`
(DCS-BIOS da el asiento: 0 piloto, 1 CPG; de CPG, George pilota y esas teclas harían otra cosa). RigControl no sabe si el menú está abierto, ni el
arma, ni si hay lista. Fuera a propósito: «Multifunctional Input» (consiente el disparo; sin tecla de serie) y W larga (con un blanco seguido
y arma asignada alterna HOLD FIRE / FREE FIRE; en las listas es zoom).

Voz de las respuestas (14/12/2026, petición del usuario: la de Windows, Helena, le sonaba artificial; eligió davefx entre 6 muestras; escenarios en
`VoiceTests` con Piper de verdad sin sonido, pantalla comprobada fuera de pantalla; SIN probar en vuelo): `NaturalVoice` (Core/Voice) = Piper
2023.11.14-2 + `es_ES-davefx-medium`, sin conexión. La dice RigControl, no el complemento (que no cambia); si falta o falla, contesta Helena por
VoiceAttack. Proceso `piper.exe` abierto durante la ejecución (JSON por la entrada, ruta del .wav por la salida; ~0,05 s por frase corta) y PlaySound
en la salida de audio predeterminada. Descarga con versión y SHA-256 fijados a `%LOCALAPPDATA%\RigControl\piper` (~100 MB: no en %APPDATA%, que
entra en las instantáneas, ni en el repo; Piper es MIT, espeak-ng GPL-3, la voz CC0). Ajustes `%APPDATA%\RigControl\voz.json` (natural, speed
0,6..1,6, volume), que valen sin reiniciar la ejecución. Deletrea sola las siglas (`SpellAcronyms`: 2-3 mayúsculas, o más sin vocales; TADS y FLIR, como palabras).
Pantalla Voz: tarjeta con Natural / Windows, velocidad, volumen, «Probar» y «Descargar».

Nivel mínimo de reconocimiento (14/12/2026; «apaga el apu» se quedaba en 54 con el 60 de antes): `confidence` en `voz.json` (20..90, 50 de
serie), deslizador en la pantalla Voz. Va en los .vap y en la huella: al cambiarlo hay que reinstalar y reiniciar VoiceAttack.

George piloto, desde el asiento del CPG (14/12/2026, SIN probar en DCS; copia `ah64d.json.antes-de-copiloto`): 32 frases más; el usuario llama
«Grogu» a George en las frases. Mismas teclas (W/S/A/D, larga > 0,5 s) y «C» = pedir/ceder los mandos (sin menú). El significado depende del modo
del menú (GND, FLT, H-B, CMBT), que DCS-BIOS no da: lo elige el usuario («grogu cambia de modo»). Condiciones: `D:SEAT_POSITION=1` y
`D:EXT_WOW_LEFT` (1 = en el suelo), porque en GND «abajo» apaga motores y «derecha» los pone al ralentí. «grogu derecha/izquierda [larga]» = pulsación
suelta del menú, en los dos asientos. Fuera a propósito: el modo DEFN (menú con LCTRL+V largo), donde «sube» cambiaría las reglas de
enfrentamiento hasta FREE FIRE; y enmascararse / posición de combate (Multifunctional Input, sin tecla de serie).

PARA SEGUIR (apuntado el 07/12/2026): 1) Apache, botones que hacen dos cosas a la vez: Moza b5 (George en DCS + RTS en el perfil) y
colectivo b3-b6 (zoom del TADS en el CPG + FCR Scan Size del piloto; mirar si DCS-BIOS da el asiento); 2) IL-2 con una misión real;
3) (✅ A: de MSFS probadas el 28/12/2026); 4) perfil de jet + marcadores del acelerador y los pedales (falta saber el avión). Por comprobar en el rig: freno y JETT
del PTO 2 solo con DCS, y hacia dónde se encienden los marcadores de los hats del Moza.

Otros pendientes (02/11/2026): (el Bravo NO se usará con DCS, decisión del usuario del 04/11/2026:
no hace falta probar luces `D:` en él; la función sigue disponible); perfil de jet (el usuario NO tiene el F-15E aunque su carpeta está en `Mods\aircraft`). (✅ El Yoke y el Bravo vuelven a detectarse: `list` y `catalog`
el 13/11/2026, los 10 dispositivos conectados con sus claves de siempre.)

## Convenciones

- Comentarios y mensajes de consola en español
- Hablar conmigo en español
