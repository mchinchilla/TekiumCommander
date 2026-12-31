# TekiumCommander — Plan de proyecto

Gestor de archivos de doble panel, multiplataforma (macOS, Linux, Windows), en Avalonia y .NET 11.
Producto de la línea Tekium.

**Estado:** M0 y M1 hechos el 2026-12-01; M2 y M3 el 2026-12-02. Verificado en macOS (Apple Silicon); M0–M1 y el
motor y adaptador de M3 también en Linux arm64 (contenedor del SDK 11). Windows, macOS x64 y Linux x64 sin ejecutar
hasta que corra la CI. M3: contrato 0.3, motor de operaciones, adaptador local de escritura y papelera (macOS y Linux),
marcado, F5–F8 y deshacer con diálogos reales, aceptación sobre la ventana real (copia masiva con conflictos sin perder
archivos) y copia de 1 GB dentro del presupuesto contra `cp` (ADR 0013, 0014, §4). Diferida por decisión: la papelera
de Windows (hoy responde "sin papelera" y se ofrece el borrado definitivo). M4 hecho el 2026-12-02: host de plugins
(ADR 0015); contrato 0.4 (ADR 0016); proveedor ZIP (ADR 0017); Enter entra al zip y F5–F8 respetan su solo lectura; la
app carga los plugins después del primer frame (ADR 0018); TAR sin comprimir (ADR 0019); aceptación: tras entrar,
salir y copiar desde un zip en la ventana real, el plugin se descarga y su contexto se recolecta (ADR 0020). Fuera de
M4: `.tar.gz` y una interfaz para descargar plugins. M5 hecho el 2026-12-02: SFTP con SSH.NET, agente propio y claves de host
(ADR 0021); contrato 0.5 para sistemas remotos (ADR 0022); plugin con aceptación en la ventana y contrato 0.6 (ADR 0023);
la subida mantiene escrituras en vuelo y los enlaces se resuelven juntos (ADR 0023
§5 y §7). Una operación copia hasta 16 archivos a la vez cuando un extremo gana con ello (ADR 0024, contrato 0.7): a
+50 ms, 100 archivos pequeños suben en 8,1 s, contra 16,7 s de OpenSSH (antes 105,6 s). M6 en curso (ADR 0025),
al 2026-12-17: `.app` de macOS por arquitectura, con `.zip`, `.pkg` y un `.pkg` universal (ADR 0034, 0049), firmados
con Developer ID y notarizados, verificado: desde la 0.5.164 el Release los publica así y Gatekeeper los acepta en
Apple silicon y en Intel (ADR 0066); Windows `Setup.exe` y portable (ADR 0030); AppImage x64 y arm64 (ADR 0031); actualizaciones con Velopack en los
tres (ADR 0032); un tag `v*` hace que GitHub arme todos los paquetes y publique el Release (ADR 0049); idiomas y
plugins del usuario en su carpeta de datos. Falta para cerrar M6 (en Windows no se firma, ADR 0065): decidir si el `.deb` sale del hito (ADR 0031 lo dejó fuera porque Velopack no lo arma), la licencia de
Inter (ADR 0027), el idioma al abrir desde el Finder sin `LANG` (ADR 0025) y ejecutar el instalador de Windows y el
AppImage x64 en máquinas reales. Fuera de los hitos, por pedido del usuario: visores como plugins (ADR 0035–0040,
0051), empaquetadores (ADR 0042), buscar archivos (ADR 0059–0061), comparar por contenido (ADR 0062), comparar directorios (ADR 0063), visor de diferencias de texto (ADR 0064), copiar desde los visores (ADR 0068) y otras mejoras
de uso.
**Documento vivo:** toda decisión nueva se registra en `docs/adr/` y se resume aquí.

---

## 1. Decisiones tomadas

| # | Decisión | Razón |
|---|---|---|
| D1 | Nombre: **TekiumCommander** (`Tekium.Commander` como raíz de namespace) | Continuidad con la familia Tekium; el nombre dice qué es sin explicación |
| D2 | **No DDD** | No hay dominio de negocio. Un `FileEntry` no tiene invariantes que defender. La complejidad real es I/O, concurrencia y UI |
| D3 | **Puertos y adaptadores**, con el VFS como puerto central | El panel nunca debe saber si muestra disco local, un ZIP o un SFTP. Es *la* decisión del proyecto |
| D4 | **Unions (C# 15) para resultados esperados**, excepciones solo para bugs | Archivo bloqueado, permiso denegado, colisión de nombre son resultados normales, no excepciones |
| D5 | **MVVM estricto** con source generators del CommunityToolkit | Nativo de Avalonia; el ViewModel depende del puerto, nunca de `System.IO` |
| D6 | **Command pattern + cola de operaciones** | Da progreso, pausa, cancelación, reintento y undo sin diseñarlos por separado |
| D7 | **ReadyToRun + plugins**, no Native AOT | AOT no puede cargar plugins (sin `AssemblyLoadContext`). R2R arranca casi igual de rápido y el Dynamic PGO gana en estado sostenido, que es como vive una app de escritorio |
| D8 | **Cero reflection** en núcleo y adaptadores | Todo por source generator: bindings, MVVM, DI, JSON, P/Invoke |
| D9 | TDD en el núcleo puro; tests de integración por SO para el I/O real | Los bugs que duelen son de plataforma (symlinks, rutas largas, case-insensitive en APFS) y no se descubren escribiendo el test primero |
| D10 | **i18n con clave compile-time y catálogo runtime**: source generator sobre `.po`, textos cargados de disco | Cero reflection y sin satellite assemblies; agregar un idioma es soltar un archivo, sin recompilar |
| D11 | **Cambio de idioma en caliente** y layouts preparados para RTL desde M2 | Retrofitear cualquiera de las dos con 40 vistas hechas cuesta diez veces más que prohibirlo hoy |
| D12 | **Búsqueda indexada detrás de `IFileIndex`, diferida a M7**, con TekiumDb y SQLite FTS5 medidos en paralelo | El puerto cuesta cero hoy. Sin línea base conocida no hay forma de saber si el motor propio va rápido, y acoplar dos productos nuevos sin diagnóstico separado es riesgo apilado |
| D13 | **Runtime-async activado en toda la solución** desde M0 ([ADR 0003](docs/adr/0003-runtime-async.md)) | Sin máquinas de estado del compilador: menos asignaciones por `await` en la ruta de I/O. No viene activado por defecto en el SDK 11.0.100 |
| D14 | **Unions como lista de tipos de caso** ([ADR 0004](docs/adr/0004-sintaxis-de-unions.md)) | Es la sintaxis que compila el SDK 11; se usan en todo resultado esperado y en todo valor "uno de N" del núcleo |
| D15 | **`.slnx` + SDK fijado en `global.json`** ([ADR 0001](docs/adr/0001-formato-solucion-y-sdk.md)) | Formato por defecto del SDK 11; evita compilar con un SDK 10 por accidente |
| D16 | **xUnit v3 sobre Microsoft.Testing.Platform** ([ADR 0002](docs/adr/0002-xunit-v3-sobre-mtp.md)) | Runner nativo de `dotnet test` en .NET 11, sin VSTest |
| D17 | **`Host` como raíz de composición (Jab) y `ITekiumModule` común a módulos internos y plugins** ([ADR 0005](docs/adr/0005-raiz-de-composicion-y-modulos.md)) | Cumple la invariante 5 con DI de tiempo de compilación, y ejercita el camino de los plugins desde M1 |
| D18 | **`FileEntry` sin nombre; listado por bloques en UTF-8; `getattrlistbulk` en macOS** ([ADR 0006](docs/adr/0006-listado-por-bloques-y-lector-bulk.md)) | Los presupuestos de §4 son inalcanzables con un `string` y un `stat` por entrada |
| D19 | **Versión del contrato; un caso nuevo en una union pública es incompatible** ([ADR 0007](docs/adr/0007-versionado-del-contrato.md)) | Las unions exhaustivas rompen a los plugins compilados contra la versión anterior |
| D20 | **Rutas: reglas del SO para `file`, `/` para todo otro esquema** ([ADR 0008](docs/adr/0008-semantica-de-rutas-por-esquema.md)) | Unidades y UNC en Windows; los plugins ven una sola forma |
| D21 | **Vista ordenada con claves ICU en paralelo; formato regional del SO, separado del idioma** ([ADR 0009](docs/adr/0009-orden-filtro-y-cultura.md)) | Orden natural por cultura de 100 000 nombres en ~30 ms; cambiar de idioma no reordena |
| D22 | **`msgctxt` como clave, miembros generados en `Strings`, catálogo validado por clave** ([ADR 0010](docs/adr/0010-contrato-de-localizacion.md)) | Bindings compilados sin claves en cadena; un `.po` roto degrada una clave, no la app |
| D23 | **El primer panel empieza a listar en `Main`** ([ADR 0011](docs/adr/0011-carga-anticipada-y-cache-de-vnodes.md)) | El listado se solapa con el arranque del framework sin tocar el contrato del puerto. En macOS listar depende de si el directorio tiene vnodes vivos: los números se reportan con ese estado |
| D24 | **Nombres primero en directorios grandes; `ListNamesAsync` con implementación por defecto (contrato 0.2)** ([ADR 0012](docs/adr/0012-nombres-primero.md)) | Primer render de 100 000 entradas en ~100 ms aun en primera visita; los plugins no implementan nada; carpetas normales sin parpadeo |
| D25 | **Escritura en interfaces opcionales, una entrada por llamada; el motor garantiza temporal + rename atómico, conflictos y deshacer (contrato 0.3)** ([ADR 0013](docs/adr/0013-operaciones-y-puerto-de-escritura.md)) | Un proveedor de escritura implementa seis métodos simples; ningún archivo truncado con el nombre real; P/Invoke en los tres SO sin excepciones |
| D26 | **Se marca por nombre; una operación actúa sobre lo marcado o el cursor, nunca sobre lo que no se ve; recarga sin historial que conserva el lugar; las preguntas de una operación pasan por `IOperationPrompts`; cerrar con una operación en curso pregunta, cancela todo y espera** ([ADR 0014](docs/adr/0014-marcado-y-recarga-de-paneles.md)) | Marcar 100 000 entradas no cuesta una cadena por fila; el filtro nunca deja marcas invisibles; todo el flujo de F5–F8 se prueba sin interfaz; cerrar nunca deja un archivo a medio escribir |
| D27 | **Un `AssemblyLoadContext` colectible por plugin, manifiesto leído antes de cargar código, `Minor` exacto mientras `Major` sea 0, catálogo copy-on-write con descarga** ([ADR 0015](docs/adr/0015-host-de-plugins.md)) | Un plugin incompatible no llega a ejecutarse; descargar se prueba con una referencia débil; las operaciones leen el catálogo sin candado mientras la UI carga o descarga |
| D28 | **Contrato 0.4: `VfsPath` con contenedor, `Unreadable`, formatos por sufijo (solo datos), búsqueda de proveedores sin retenerlos, lectura con acceso aleatorio opcional; la versión de contrato se lee de la referencia compilada del plugin** ([ADR 0016](docs/adr/0016-contrato-archivos-comprimidos.md)) | Entrar a un `.zip` sin casos especiales en panel ni operaciones; navegar no ejecuta código de plugin; un proveedor ajeno nunca queda anclado y el plugin se puede descargar |
| D29 | **Proveedor ZIP propio y de solo lectura: lector del directorio central (zip64, CP437, autoextraíbles), índice sin asignar por entrada al listar, nombres hostiles rechazados, CRC y tope de tamaño al leer, índice revalidado con `stat`** ([ADR 0017](docs/adr/0017-proveedor-zip.md)) | `ZipArchive` lanza ante datos dañados y asigna por entrada; un gestor de archivos abre zips hostiles |
| D30 | **Plugins desde `plugins/<carpeta>/` junto al ejecutable, cargados en el pool después del primer frame; publicados en IL fuera del composite; resultados al log** ([ADR 0018](docs/adr/0018-carga-de-plugins-en-la-app.md)) | Ningún plugin paga el arranque ni lo puede impedir; medido: arranque sin cambio, carga 9–17 ms, primera entrada a un zip de 100 000 entradas 115–123 ms |
| D31 | **Proveedor TAR solo para `.tar` sin comprimir, con lector de cabeceras propio; árbol, caché y listar/stat/abrir comunes a los formatos (`ArchiveFileSystem<T>`); en tar gana la última de dos entradas con el mismo nombre** ([ADR 0019](docs/adr/0019-proveedor-tar.md)) | `.tar.gz` no tiene acceso aleatorio: cada lectura descomprimiría desde el inicio y copiar un árbol sería cuadrático; `TarReader` lanza ante datos dañados. Enmendada por ADR 0042: `.tar.gz` y `.tgz` se leen descomprimiendo hacia adelante, con descompresores reutilizados entre entradas |
| D32 | **Descargar un plugin espera las operaciones, quita sus registros y saca los paneles de sus rutas; la app solo guarda datos del contrato** ([ADR 0020](docs/adr/0020-descarga-de-plugins-tras-uso.md)) | Aceptación de M4: tras uso real el contexto se recolecta; un panel no queda mostrando una ubicación sin proveedor |
| D33 | **SFTP con SSH.NET 2026.0.0 (cero advertencias de recorte); agente SSH propio; confiar en `~/.ssh/known_hosts` sin escribirlo, aceptar en un archivo propio, clave cambiada siempre rechazada; contraseñas solo en memoria; cierre del módulo antes de descargar** ([ADR 0021](docs/adr/0021-sftp-biblioteca-claves-y-credenciales.md)) | Un cliente SSH conectado retiene el contexto del plugin (spike); SSH.NET no trae agente ni `known_hosts` |
| D34 | **Contrato 0.5: `VfsPath.Authority` normalizada en un solo lugar y resuelta al escribirla; `esquema://` y `file://` en la barra; `Unavailable` detiene la operación; preguntas tipadas de una en una (`PromptRelay`, sin ventana: rechazo); cierre del módulo con `IAsyncDisposable` antes de descargar; carpeta propia por módulo** ([ADR 0022](docs/adr/0022-contrato-0-5-sistemas-remotos.md)) | Un proveedor sirve a muchos servidores; un servidor caído no debe costar un tiempo de espera por archivo; un cliente conectado retiene el plugin |
| D35 | **Plugin SFTP con sus dependencias en su carpeta; `Register` sin tipos de SSH.NET** ([ADR 0023](docs/adr/0023-plugin-sftp.md)) | Primer plugin con dependencias propias: deben cargarse en su contexto y descargarse con él |
| D36 | **Enlaces en SFTP por su entrada listada, nunca por ruta; una conexión por servidor, sin reintentar escrituras** ([ADR 0023](docs/adr/0023-plugin-sftp.md)) | SSH.NET resuelve toda ruta con `realpath`: borrar un enlace por ruta borra su destino |
| D37 | **Claves de host: solo se negocian los tipos conocidos; nunca un handshake abierto detrás de una pregunta** ([ADR 0023](docs/adr/0023-plugin-sftp.md)) | Otro tipo de clave nunca parece una clave cambiada, y el usuario acepta exactamente la clave que vio |
| D38 | **ssh-agent propio; un agente que no firma envía una firma vacía bien formada; claves en tandas de 5** ([ADR 0023](docs/adr/0023-plugin-sftp.md)) | Las claves privadas nunca entran al proceso; una negativa del agente no tumba la conexión, y MaxAuthTries nunca deja a la contraseña sin turno |
| D39 | **Contrato 0.6: `SecretQuestion.Retry`; un corte del inicio de sesión con claves pendientes no cuenta como contraseña rechazada; medición SFTP en enlace lento por número de peticiones** ([ADR 0023](docs/adr/0023-plugin-sftp.md)) | El usuario sabe que la contraseña anterior falló, sin que se le pida una que nunca se probó; el número de peticiones es determinista, el tiempo con `netem` no |
| D40 | **Subida SFTP con escrituras en vuelo: `UploadFileAsync` de SSH.NET tras un `Pipe`, como mucho 1 MB sin confirmar (decidido frente a los 2 MB de OpenSSH), barrera (`stat`) cuando las confirmaciones se detienen; tras una escritura rechazada se retira la conexión** ([ADR 0023](docs/adr/0023-plugin-sftp.md) §5) | Una escritura por ida y vuelta hacía subir 51× más lento que OpenSSH; una escritura rechazada nunca se confirma y SSH.NET no cierra su archivo, que retiene el espacio mientras la conexión viva |
| D41 | **Antes de copiar, el motor resuelve el destino y pide su entrada solo si algo resuelve; un enlace a nada lo detecta el `rename` sin reemplazo** ([ADR 0023](docs/adr/0023-plugin-sftp.md) §6) | En SFTP la entrada de un nombre inexistente cuesta listar la carpeta: copiar a una carpeta grande costaba un listado por archivo. La comprobación previa es consultiva; decide el `rename` |
| D42 | **Al listar en SFTP, los enlaces se resuelven juntos, hasta 32 a la vez, sobre la misma conexión** ([ADR 0023](docs/adr/0023-plugin-sftp.md) §7) | Saber si un enlace lleva a una carpeta hace falta para ordenar y dibujar el panel; de a uno, 1 000 enlaces eran 2 000 idas y vueltas |
| D43 | **El `.part` del plugin SFTP se queda: es parte de "nunca por ruta"; su commit va por la entrada (`UpdateStatus`, `MoveTo`). Costo por archivo fijado en un test (19 peticiones)** ([ADR 0023](docs/adr/0023-plugin-sftp.md) §8) | SSH.NET resuelve toda ruta que abre o renombra: crear o renombrar por ruta sobre un enlace a nada crearía su destino. El commit por ruta ya lo hacía (bug corregido) |
| D44 | **Hasta 16 archivos a la vez dentro de una operación cuando un extremo gana con ello (`MaxConcurrentTransfers`, `GainsFromConcurrentTransfers`, contrato 0.7); preguntas de a una; presupuesto de subida por conexión** ([ADR 0024](docs/adr/0024-copias-en-paralelo.md)) | Por SFTP cada archivo pequeño cuesta 19 idas y vueltas necesarias en serie; solaparlas es lo único que cierra la brecha con OpenSSH (6,3×) |
| D45 | **Empaque: scripts por sistema en `packaging/` sobre la salida de `publish`; la carpeta de instalación es de solo lectura y lo que agrega el usuario va a su carpeta de datos; `.app` ad hoc por arquitectura (`com.tekium.commander`, macOS 14), Windows `.zip` portable, AppImage y `.deb`** ([ADR 0025](docs/adr/0025-empaque.md)) | Las herramientas de cada sistema quedan fuera del build; un bundle firmado no admite archivos sueltos; la firma real llega sin cambiar el empaque |
| D46 | **Búsqueda al teclear: escribir sobre las filas lleva el cursor al primer nombre que empieza por lo escrito (pausa de 1 s, misma letra = siguiente), con la cultura del orden; filtro por el primer byte de la clave ICU y reparto entre núcleos** ([ADR 0026](docs/adr/0026-busqueda-al-teclear.md)) | Lo que hacen Total Commander, Finder y el Explorador. Una tecla sin coincidencia en 100 000 filas: 7,2 ms, contra 80 ms comparando todo en un núcleo |
| D47 | **Aspecto moderno por defecto sin costo (capas, esquinas, cursor píldora, sin sombras ni transiciones); OpenMono incluida para rutas y tamaños; ninguna ligadura en nombres ni rutas** ([ADR 0027](docs/adr/0027-aspecto-y-fuente-monoespaciada.md)) | La fuente no cuesta nada medible; la regla de ligaduras ~13 ms una vez al arrancar y nada por fila. Inter mostraba `a->b 3x4` como `a→b 3×4` |
| D48 | **Configuración del aspecto: material (sólida, translúcida, desenfocada), esquinas y densidad de filas, guardada en `<datos>/settings.json`** ([ADR 0028](docs/adr/0028-configuracion-del-aspecto.md)) | Por defecto, el aspecto del ADR 0027 sin costo; las capas se vuelven traslúcidas solo si el sistema lo concede; JSON por generador con valores tolerantes |
| D49 | **El idioma elegido y los archivos ocultos se recuerdan en `settings.json`; "Como el sistema" vuelve a seguir al SO** ([ADR 0029](docs/adr/0029-idioma-y-ocultos-recordados.md)) | Sin elección no se guarda nada; un idioma sin catálogo o mal escrito cae al del sistema; los ocultos se aplican antes de la carga temprana |
| D50 | **Windows con Velopack: `Setup.exe` por usuario y `.zip` portable para x64 y arm64, armados desde macOS; ícono y versión en el `.exe`; el gancho de Velopack solo con sus argumentos** ([ADR 0030](docs/adr/0030-windows-con-velopack.md)) | Pedido del usuario. `Run()` en cada arranque costaba 20 ms sin feed de actualizaciones; instalar y SmartScreen sin verificar (no hay Windows), sin firma |
| D51 | **Linux con Velopack: solo AppImage para x64 y arm64, armado en un contenedor (`mksquashfs`, SDK 10 para `vpk`); verificado por contenido en ambas y ejecutado en arm64** ([ADR 0031](docs/adr/0031-linux-con-velopack.md)) | Pedido del usuario. Velopack no arma `.deb`, que queda fuera por ahora; x64 sin ejecutar, integración con el escritorio sin probar, sin firma |
| D52 | **Actualizaciones con Velopack: feed `https` configurable (sin dirección por defecto), búsqueda automática una vez al día y desactivable, descarga en segundo plano, instala al reiniciar o al cerrar; `Run()` sigue fuera del arranque gracias a un locator propio** ([ADR 0032](docs/adr/0032-actualizaciones-con-velopack.md)) | Pedido del usuario. Probado de punta a punta en Linux arm64 (0.5.0 → 0.5.1 cerrando y reiniciando); Windows sin verificar; sin firma, por eso solo `https` |
| D53 | **Barra de herramientas: nueve botones en orden fijo (navegación, operaciones, deshacer), cuáles y con o sin etiquetas configurable, oculta por defecto y construida después del primer cuadro; Ctrl/⌘+R recarga** ([ADR 0033](docs/adr/0033-barra-de-herramientas.md)) | Pedido del usuario. Visible y construida con la ventana costaba ~9 ms del primer cuadro; diferida, dentro del ruido |
| D54 | **macOS con Velopack: `vpk` arma el `.app` y lo firma ad hoc (`--signAppIdentity -`), con `.zip` y `.pkg`; se actualiza como Windows y Linux** ([ADR 0034](docs/adr/0034-macos-con-velopack.md)) | Pedido del usuario. Una actualización deja el sello roto (firmas en atributos extendidos que el `.nupkg` pierde): inocuo ad hoc, a resolver con Developer ID |
| D55 | **Visores como plugins (contrato 0.8): el plugin reconoce el archivo por su cabeza y entrega un modelo; la app lo dibuja. Primero, el visor de texto: decide el contenido, no el nombre; índice disperso de líneas, nunca lee el archivo entero** ([ADR 0035](docs/adr/0035-visores-y-visor-de-texto.md)) | Pedido del usuario, adelantado a M6. Un control de Avalonia no puede cruzar el contrato; la primera pantalla no espera a contar las líneas, esté el archivo en disco, en un `.zip` o por SFTP |
| D56 | **Visor de imágenes (contrato 0.9): el plugin reconoce PNG, JPEG, GIF, BMP, WebP e ICO por su firma y lee de las cabeceras el tamaño y la orientación EXIF; la app decodifica con Skia, con límites de memoria medidos** ([ADR 0036](docs/adr/0036-visor-de-imagenes.md)) | Pedido del usuario. El códec ya está en la app; uno nativo dentro de un plugin colectible no se sabe si se descarga. Una imagen ya decodificada no retiene al plugin |
| D57 | **Visor de PDF (contrato 0.10): PDFium nativo dentro del plugin, con enlaces `LibraryImport` propios; el archivo entero en memoria nativa (hasta 512 MiB); el contrato es de documentos paginados, no de PDF; la app pide cada página al ancho en que la muestra** ([ADR 0037](docs/adr/0037-visor-de-pdf.md)) | Pedido del usuario. No hay motor de PDF administrado maduro. Primera biblioteca nativa en un plugin: carga, se descarga y vuelve a cargar, probado. ~7,5 MB por sistema |
| D58 | **Visor de Word (contrato 0.11): el plugin lee el `.docx` con `ZipArchive` y `XmlReader` y entrega texto con formato como datos planos (párrafos, tablas, imágenes codificadas); la app lo refluye al ancho de la ventana, no lo pagina** ([ADR 0038](docs/adr/0038-visor-de-docx.md)) | Pedido del usuario. No hay motor libre de maquetación de Word que quepa en un plugin (LibreOffice); la BCL basta para leerlo. Sin dependencias: 100 KB. Descargar el plugin no cierra la ventana |
| D59 | **Visor de hojas de cálculo (contrato 0.12): el plugin lee el `.xlsx` con `ZipArchive` y `XmlReader` y entrega celdas sin formatear de 24 bytes, con cadenas y estilos del libro; la app formatea solo lo que dibuja, en la cultura del usuario, con el formateador de `Core`, en una cuadrícula dibujada a mano; tope de 4 millones de celdas, con aviso** ([ADR 0039](docs/adr/0039-visor-de-xlsx.md)) | Pedido del usuario. Una hoja puede tener millones de celdas: ni un objeto por celda ni una cadena por celda al abrir. El paquete OOXML se comparte con el visor de Word como código, no como ensamblado. Sin dependencias: 53 KB |
| D60 | **Visor de presentaciones (contrato 0.13): el plugin lee el `.pptx` y resuelve la herencia de patrón, diseño y tema, las formas predefinidas y las geometrías propias; entrega elementos en puntos con trazados, rellenos, contornos, texto, tablas e imágenes codificadas; la app graba cada diapositiva una vez en un `DrawingGroup` y solo la reproduce al dibujar; topes por diapositiva y por presentación, con aviso** ([ADR 0040](docs/adr/0040-visor-de-pptx.md)) | Pedido del usuario. Sin la herencia, una diapositiva se ve vacía; resolverla en el plugin deja a la app sin conocer DrawingML. Una forma desconocida se ve como su rectángulo. El paquete y la lectura del archivo se comparten con los otros visores de Office como código. Sin dependencias: 124 KB |
| D61 | **Pestañas en cada panel: cada una es un `PanelViewModel` propio (historial, marcas, orden); Ctrl/⌘+T, Ctrl/⌘+W, Ctrl+(Mayús+)Tab, clic y clic del medio; tira solo con más de una; se recuerdan en `settings.json` como datos (esquema, ruta, servidor, archivo contenedor); al arrancar solo se lista la visible de cada lado y del disco local, y la de un archivo comprimido o servidor sigue cuando cargan los plugins** ([ADR 0041](docs/adr/0041-pestanas-de-panel.md)) | Pedido del usuario. `Left`/`Right` siguen siendo paneles: operaciones y visores no cambian. Las pestañas de fondo no leen ni conectan nada hasta mostrarse; arranque sin cambio (256–276 ms con 8 pestañas). La ruta mostrada no sirve para guardar: leerla exige los plugins |
| D62 | **Empaquetadores (contrato 0.14): `IArchivePacker`/`IArchiveWriter` en el plugin, `PackWalker` en Operations; Alt+F5 empaqueta en zip, tar o tar.gz (escritor tar propio, ustar + PAX; zip con `ZipArchive.CreateAsync`), Alt+F9 desempaqueta con el motor de copia (una carpeta por archivo, con el nombre sin su sufijo), Alt+Shift+F9 lee todo y dice qué comprobó; `.tar.gz`/`.tgz` se leen** ([ADR 0042](docs/adr/0042-empaquetadores.md)) | Pedido del usuario. El plugin pone el formato y la app la interfaz y la operación. Temporal y renombrado como la copia; un archivo que cambia a mitad abandona el archivo comprimido. `TarWriter` rechaza orígenes que no permiten moverse. Copiar un `.tar.gz` entero descomprime una vez. 7z, RAR, bz2 y xz con SharpCompress en el paso siguiente |
| D63 | **7z, RAR, `.tar.bz2` y `.tar.xz` se leen con SharpCompress; `.tar.bz2` también se empaqueta: la biblioteca corre en un hilo propio por archivo abierto, sus excepciones se traducen a resultados en una sola frontera, el contenido de cada entrada se verifica siempre (CRC propio en 7z, el del lector en RAR), 7z sigue dentro del bloque y RAR se lee con el lector secuencial** ([ADR 0043](docs/adr/0043-sharpcompress-7z-rar-bzip2-xz.md)) | Pedido del usuario (paso 2 del ADR 0042). SharpCompress es MIT, sin reflection en runtime, pero síncrona: en el pool bloquearía hilos con un origen remoto. El acceso directo a RAR no verifica nada y en uno sólido da bytes equivocados. Sin contraseñas ni volúmenes; no escribe 7z ni xz |
| D64 | **Empaquetar, Desempaquetar y Probar en la barra de herramientas, en un grupo propio antes de Deshacer; `settings.json` guarda también `offered` (los botones que existían al escribirse) y un botón más nuevo que la lista se muestra; sin espacio, las etiquetas se quitan desde el último botón, y sin espacio ni para los íconos la barra se recorta** ([ADR 0044](docs/adr/0044-empaquetadores-en-la-barra.md)) | Pedido del usuario. Sin `offered`, quien ya guardó la barra nunca vería los botones nuevos. Con quince botones la barra no cabía a 1280 px y se dibujaba sobre las opciones de vista |
| D65 | **RePág, AvPág, Inicio y Fin mueven el cursor, no solo la vista; la ventana guarda en `settings.json` su lugar normal y si estaba maximizada, lo anota en memoria y lo escribe solo al cerrar, y al abrir lo usa solo si una pantalla muestra su franja de título** ([ADR 0045](docs/adr/0045-lugar-de-la-ventana-y-teclas-de-pagina.md)) | Pedido del usuario. El `ScrollViewer` desplazaba sin mover el cursor y la siguiente flecha volvía atrás. Un monitor desconectado no debe dejar la ventana fuera de alcance |
| D66 | **La versión es `Major.Minor` del csproj (a mano, por hito) más la cantidad de commits como tercer número (`0.5.87`), y el commit va como metadato de build (`0.5.87+32ff5f`, `-dirty` si el árbol tenía cambios), visible en el `.exe`, al pie de Configuración y en el nombre de los paquetes de Windows; en `artifacts/packages` queda solo el último por arquitectura** ([ADR 0046](docs/adr/0046-version-con-commit.md)) | Pedido del usuario. La versión no subía y dos paquetes `0.5.0` no se distinguían ni se actualizaban uno al otro. Un hash no tiene orden: como prerelease rompería la comparación de actualizaciones |
| D67 | **Al empaquetar, macOS deja fuera `.DS_Store` y, aparte, `__MACOSX` y los `._`; dos casillas en Configuración, marcadas por defecto, visibles y aplicadas solo en macOS; lo excluido no se informa ni se cuenta** ([ADR 0047](docs/adr/0047-empaquetar-sin-metadatos-de-macos.md)) | Pedido del usuario. Son archivos del sistema, no del usuario, y en otro sistema son basura. Los `._` llevan atributos que alguien puede querer conservar: por eso van en otra casilla |
| D68 | **Enter o doble clic sobre un archivo local que no es un comprimido lo abre con la aplicación asociada del sistema (lanzador de Avalonia); dentro de un comprimido o en un servidor, todavía no; si el sistema no puede, se informa** ([ADR 0048](docs/adr/0048-abrir-con-la-aplicacion-del-sistema.md)) | Pedido del usuario: Enter sobre un `.pkg` no hacía nada, ni avisaba. Extraer a un temporal para abrir lo remoto necesita decidir cuándo borrarlo |
| D69 | **Un tag `v<versión>` hace que GitHub Actions genere todos los paquetes y publique el Release; las apps se actualizan desde `releases/latest/download`. El bundle de macOS lleva solo el ejecutable en `Contents/MacOS` y todo lo demás en `Resources`, así que ninguna firma vive en atributos: el `.zip` sale sin `__MACOSX` y una actualización conserva el sello. Hay un `.pkg` universal que instala arm64 o x64** ([ADR 0049](docs/adr/0049-paquetes-en-github-releases.md)) | Pedido del usuario. El repositorio es público para que la app descargue sin token. .NET no hace binarios universales: el `.pkg` elige al instalar |
| D70 | **+ marca y − desmarca por patrón (comodín o subcadena, varios con `;`); se escucha el carácter, no la tecla; con una búsqueda al teclear en curso son parte del nombre; solo archivos salvo la casilla «También carpetas»; vacío no marca nada; se ofrece el último patrón de la sesión; `*` invierte todo lo que se ve, carpetas incluidas (revisado el 2026-12-08: así lo hace Total Commander); Ctrl/⌘+A marca todo** ([ADR 0050](docs/adr/0050-marcar-por-patron.md)) | Pedido del usuario, como el «Seleccionar grupo» de Total Commander. El carácter funciona en toda distribución y sin teclado numérico; solo lo visible, como todo marcado |
| D71 | **Visor de Markdown como plugin: Markdig convierte el `.md` en el mismo `RichDocument` del visor de Word, sin cambiar contrato ni app; confianza 70 sobre el 60 del texto; hasta 4 MiB; lo que Markdig rechaza se ve como texto fuente; imágenes solo de al lado, por el proveedor y tras `StatAsync`, nunca de la web; HTML como su texto; código largo en tramos de 100 líneas; sin listas de colección hacia la app** ([ADR 0051](docs/adr/0051-visor-de-markdown.md)) | Pedido del usuario. El modelo de Word ya dibuja títulos, listas, tablas, vínculos e imágenes. Analizar crece al cuadrado con documentos armados a propósito: 2 MB tardan 3 s |
| D72 | **Conexiones (contrato 0.15): Ctrl/⌘+F o el botón Conexiones abren los servidores guardados en `settings.json` (nombre y ubicación, nunca contraseña); Conectar los abre en el panel activo. `IConnectionSource` deja que un módulo ofrezca servidores: el plugin SFTP ofrece los `Host` de `~/.ssh/config`, leído como `ssh -G` (primer valor gana, `IdentityFile` se acumula, patrones contra el nombre dado, `Include`, tokens); sus `IdentityFile` e `IdentitiesOnly` se usan al conectar. Sin `Match`, `ProxyJump` ni `sftp://alias/` en la barra** ([ADR 0052](docs/adr/0052-conexiones-y-ssh-config.md)) | Pedido del usuario. La app no sabe de SFTP: protocolos y servidores ofrecidos vienen de los módulos, y lo que recibe lo copia. La barra completa usuario y puerto antes de que el plugin vea la dirección, así que un alias escrito no se puede resolver bien |
| D73 | **Renombrar con Shift+F6, como Total Commander, o F2, como el Explorador de Windows y los gestores de Linux: la entrada bajo el cursor, archivo o carpeta, sin mirar las marcas. Diálogo con el nombre actual y solo la raíz seleccionada (sin la extensión); un nombre inválido se vuelve a preguntar. `RenameRequest` en la cola: un solo rename sin reemplazar, nunca copia y borra, deshecho con Ctrl+Z como un movimiento. Cambiar solo mayúsculas es renombrar. El otro panel sigue a la carpeta renombrada. Sin botón en la barra** ([ADR 0053](docs/adr/0053-renombrar.md)) | Pedido del usuario. F6 ya mueve al otro panel; Shift+F6 es la tecla de Total Commander y estaba libre. La validación de nombres pasa a `Core`, con las reglas de Windows (sin punto ni espacio final) también para F7 |
| D74 | **Los paneles siguen los cambios hechos fuera de la app (contrato 0.16): `IWatchableFileSystemProvider` opcional avisa «algo cambió» y el panel relee la carpeta entera, como Ctrl/⌘+R; en disco local con `FileSystemWatcher`. Solo la carpeta visible de la pestaña en pantalla, armada en el pool antes de leer. Una ráfaga es un listado (250 ms sin avisos, o como mucho 2 s o 20× el último listado); el listado llega completo, el cursor se toma al llegar y la vista no se desplaza; no relee con una ruta a medio escribir ni una búsqueda al teclear; cada relectura arma una vigilancia nueva; carpeta borrada: sube a la más cercana. Ninguna vigilancia mientras una operación pregunta o corre; su relectura la vuelve a armar** ([ADR 0054](docs/adr/0054-vigilancia-de-carpetas.md)) | Pedido del usuario: borró dos archivos desde una terminal y el panel los seguía mostrando. Releer evita reconciliar eventos perdidos o fusionados y no es una caché. Sin la pausa, cada F5–F8 listaba dos veces. Arranque sin cambio (676 → 664 ms); vigilar `/` en reposo cuesta ~0,12 % de un núcleo. Windows sin verificar |
| D75 | **Ver y cerrar las sesiones remotas (contrato 0.17): `IRemoteSessions` por esquema lista lo conectado o conectando, avisa cambios y desconecta (cancela el intento, cierra la conexión, olvida la contraseña). La app llama «en uso» a eso más todo servidor donde hay un panel o pestaña; un botón sobre los paneles, visible solo entonces, y la ventana Conexiones los muestran y desconectan: primero los paneles van a la carpeta personal, después se cierra la sesión; nunca durante una operación. Borrar una conexión guardada no desconecta. Teclas de borrado del sistema: Supr/Mayús+Supr en Windows y Linux, ⌘⌫/⌘⌥⌫ en macOS, además de F8; × en cada pestaña** ([ADR 0055](docs/adr/0055-sesiones-remotas-y-desconectar.md)) | Pedido del usuario: una sesión SFTP no se podía cerrar y una ruta local escrita en un panel remoto pedía la contraseña (ADR 0022 la interpreta en el servidor). Solo «conectado» no cubría ese caso: no había sesión, solo un panel |
| D76 | **Favoritos: nombre y lugar (cualquier `VfsPath`: disco, servidor, dentro de un archivo comprimido) en `settings.json`. Ctrl/⌘+D los abre como menú y guarda la carpeta actual, con o sin barra. La barra es una línea delgada sobre los paneles, apagada por omisión, que se activa en Configuración o con el clic derecho de la franja superior; nunca una segunda línea: lo que no cabe va a ». Clic abre en el panel activo, clic central en una pestaña nueva; se arrastran para ordenar; clic derecho renombra, apunta a la carpeta actual, mueve o quita. Un lugar que ya no existe abre la carpeta más cercana y no se borra solo** ([ADR 0056](docs/adr/0056-favoritos.md)) | Pedido del usuario: una barra de favoritos sutil que se pueda apagar. El menú, como la *Directory Hotlist* de Total Commander, no ocupa espacio; la barra es para el ratón |
| D77 | **Espacio marca y, sobre una carpeta, la mide en segundo plano, como en Total Commander; Alt+Mayús+Intro mide todas las de la vista, una tras otra, sin marcar ni seguir enlaces; Insert y Mayús+flechas solo marcan. `FolderSizer` (Operations) lista cada carpeta una vez en cualquier sistema de archivos, no sigue ni cuenta enlaces, y una subcarpeta ilegible da un mínimo («≥»). El tamaño va a la columna de la carpeta y el resumen de marcados suma el total cuando todas las carpetas marcadas lo tienen. Solo en memoria: se olvida al ir a otra carpeta, con Ctrl/⌘+R o al terminar una operación** ([ADR 0057](docs/adr/0057-tamano-de-carpetas-con-espacio.md)) | Pedido del usuario: marcar ya era como en Total Commander, pero Espacio no calculaba el tamaño. Una suma parcial engañaría, por eso el resumen espera; un tamaño viejo sería un error de corrección, por eso no se guarda |
| D78 | **Arrastrar y soltar: lo marcado (o la fila apretada si no está marcada) sale de un panel con un formato propio del proceso, que lleva cualquier `VfsPath`, y como archivos del sistema para las rutas locales. Soltar en un panel copia (mueve con Mayús, o ⌘ en macOS) a la carpeta bajo el puntero o a la del panel, tras la misma pregunta de F5/F6. No se acepta en un archivo comprimido, en la misma carpeta ni dentro de sí misma. Una carpeta soltada en la barra de favoritos se guarda donde cae** ([ADR 0058](docs/adr/0058-arrastrar-y-soltar.md)) | Pedido del usuario: no había arrastrar y soltar entre paneles, con Finder ni a la barra. La pregunta se conserva porque un error del ratón no debe costar una copia o un movimiento |
| D79 | **Buscar archivos (Alt+F7) como el *Find Files* de Total Commander: nombre (comodines con `;`, exclusión con `|`, o expresión regular) y, opcional, texto en el contenido (mayúsculas, palabra completa, expresión regular no retroactiva, «no contiene»; UTF-8, UTF-16, Latin-1), en una o varias carpetas de cualquier sistema de archivos, a la profundidad pedida. Recorrido directo, sin índice ni caché: hasta 8 carpetas a la vez con el listado completo (el de solo nombres toma un enlace a carpeta por carpeta), nombres comparados desde los bytes del listado sin asignar, enlaces no seguidos, lo ilegible contado. Resultados en lotes cada 100 ms; Intro va al archivo, F3 lo ve** ([ADR 0059](docs/adr/0059-buscar-archivos.md)) | Pedido del usuario: una búsqueda seria en rendimiento. En macOS, 3,7× más rápida que `find` por nombre y 3,1× que `grep` por texto en el mismo árbol; el índice sigue esperando a M7 |
| D80 | **Los resultados de una búsqueda en una pestaña propia (el *Feed to listbox* de Total Commander, sin reemplazar el panel): una ubicación virtual de solo lectura `found:///N` que solo se lista; cada entrada bajo su ruta completa; `PanelViewModel.EntryPath` es la única costura que da la ruta real de una fila, y las operaciones ven siempre rutas reales; cada listado vuelve a preguntar por cada entrada, así lo borrado o movido desaparece; las pestañas guardadas anotan la carpeta buscada** ([ADR 0060](docs/adr/0060-resultados-en-una-pestana.md)) | Pedido del usuario. Como ubicación virtual, pestañas, historial, orden, filtro y recarga funcionan sin casos especiales; no se acepta como destino ni se vigila porque esas dos cosas ya se deciden por las interfaces del proveedor |
| D81 | **Búsqueda dentro de los visores (F7 o Ctrl+F; Intro y F3 siguiente, con Mayús anterior; Esc cierra la barra antes que el visor): una sola barra para todos y el mismo motor de Alt+F7, que ahora dice dónde está cada coincidencia; el visor de texto recorre el archivo por la lectura por líneas que ya tenía, sin tocar el contrato de plugins, da la vuelta al llegar al final y abre un archivo encontrado por su texto ya en ese texto; Markdown, Word, Excel y PowerPoint encuentran todo de una vez y dicen «3 de 12»; el PDF por una interfaz opcional del contrato 0.18 (`IPageText`) que da el texto y la caja de cada carácter** ([ADR 0061](docs/adr/0061-busqueda-en-los-visores.md)) | Un motor aparte daría reglas distintas a las de Alt+F7 para la misma pregunta; un método de búsqueda nuevo en `ITextDocument` cambiaba el contrato y la medición no lo pidió: 1 GB y 12 millones de líneas en cerca de 1 s con caché caliente; se busca al pedirlo y no al teclear porque en un archivo de varios GB cada tecla lanzaría un recorrido |
| D82 | **Comparar por contenido (Ctrl+Mayús+D, ⌘⇧D): dos archivos byte a byte, en cualquier sistema de archivos, elegidos como en Total Commander (dos marcados en un panel, o uno en cada panel: el marcado, el del mismo nombre o el del cursor); primero el tamaño, y si difiere no se lee nada; luego los dos a la vez en bloques de 1 MiB llenados antes de comparar, con `CommonPrefixLength`; dice «idénticos», los dos tamaños o la primera posición distinta; un fallo de lectura dice qué archivo falló, nunca «distintos»; el motor (`ContentComparer`) no depende de la cola, para que la comparación de directorios lo use por par** ([ADR 0062](docs/adr/0062-comparar-por-contenido.md)) | Pedido del usuario, primer paso de comparar directorios y del visor de diferencias. Las lecturas cortas de SFTP o de un zip desalinearían los dos lados. Con 1 GB en caché, 145 ms contra 1,4 s de `cmp` en macOS |
| D83 | **Comparar directorios (Mayús+F2, como en Total Commander): marca en los dos paneles los archivos de un solo lado, el más nuevo de cada par y los dos de un par con la misma fecha y distinto tamaño; fechas a 2 s o menos son iguales; nombres exactos, como en comparar por contenido, en forma C de Unicode; las carpetas no se marcan; solo lo que muestran las vistas, y se rechaza si algún panel no tiene su carpeta leída entera (cargando, solo nombres, cortada por un error, resultados de búsqueda); no lee archivos ni pasa por la cola; Alt+Mayús+F2 además lee en la cola cada par del mismo tamaño y no marca los idénticos aunque tengan otra fecha; un par ilegible se informa y no se marca; cancelado, no cambia ninguna marca** ([ADR 0063](docs/adr/0063-comparar-directorios.md)) | Pedido del usuario, segundo paso tras ADR 0062. FAT y zip guardan la hora en pasos de 2 s. Un listado incompleto haría que lo que falta pareciera de un solo lado, listo para F5 o F8. 100 000 contra 100 000 en 29,5 ms |
| D84 | **Visor de diferencias de texto: Ctrl+Mayús+D (⌘⇧D) compara primero los bytes y, si dos archivos difieren y los dos se abren como texto (el visor más seguro que dé líneas), los muestra lado a lado en lugar del diálogo; cada línea se reduce a un número por un hash FNV-1a de 64 bits sin guardar su texto, y una línea cortada al leerla no es igual a ninguna; Myers O(ND) en espacio lineal con tope, que si se agota da el resto como un reemplazo y lo dice; las filas se calculan desde los tramos; F8 y Mayús+F8 recorren las diferencias; si solo difieren los saltos de línea o la codificación, lo dice; solo lectura, sin ignorar espacios** ([ADR 0064](docs/adr/0064-visor-de-diferencias.md)) | Pedido del usuario, tercer paso tras ADR 0062 y 0063. Sin atajo nuevo: saber si son texto lo decide la aplicación. 100 000 líneas con 1 % cambiado en 31 ms y 8,9 MB |
| D85 | **Rechazada: no se firma en Windows; los paquetes siguen sin firmar y quien no quiera el aviso de Defender compila desde el código fuente (MIT).** Se analizó firmar gratis con SignPath Foundation, en dos rondas alrededor de `vpk pack` (recolectar lo que `vpk` firmaría, firmarlo en SignPath, empacar reemplazando cada archivo por su copia firmada según su SHA-256 y firmar `Setup.exe` al final), sin pagar nada ([ADR 0065](docs/adr/0065-firma-authenticode-en-windows.md)) | Defender puso en cuarentena el `Setup.exe` sin firma en un Windows 11 real. El usuario no paga por firmar un proyecto que no genera dinero, y después decidió que la firma no es importante |
| D86 | **macOS con Developer ID y notarización: `build.sh` y `universal.sh` firman con Developer ID, notarizan y grapan el `.app`, el `.zip` y los `.pkg` cuando el entorno nombra las identidades y el perfil de `notarytool`; si no, ad hoc como antes. En el CI, un llavero del propio run armado desde los secretos; un tag sin ellos falla** ([ADR 0066](docs/adr/0066-developer-id-y-notarizacion-en-macos.md)) | Gatekeeper bloquea la app ad hoc y, desde Sequoia, abrirla pide pasar por Ajustes del Sistema. El usuario renovó su membresía de Apple; en Windows no se firma (ADR 0065) |
| D87 | **Pestañas con el ratón: se arrastran para ordenarlas o pasarlas al otro panel, con su historial y sus marcas (una línea marca dónde caerá; se mueve al soltar) y un doble clic en la parte libre de la tira abre una al final. Arrastre propio con el puntero, no el del sistema** ([ADR 0067](docs/adr/0067-pestanas-con-el-raton.md)) | Pedido del usuario, como en VS Code. Mover la pestaña durante el arrastre recrearía su botón y perdería la captura del puntero |
| D88 | **Copiar desde los visores: texto, PDF, Word, Markdown, PowerPoint y diferencias, un lado a la vez (ratón, doble y triple clic, Mayús+clic, Ctrl/⌘+A), rango de Excel separado por tabuladores e imagen completa y derecha; el mismo menú contextual en todos; se copia lo que dice el archivo (tabulaciones, líneas enteras), releyéndolo por el contrato, y en Excel lo que se ve; tope de 32 Mi caracteres: pasado, no se copia nada y se dice** ([ADR 0068](docs/adr/0068-copiar-desde-los-visores.md)) | Pedido del usuario. La selección son dos posiciones, así que un archivo de varios GB no se carga. En PDF el texto se lee fuera de la interfaz, página por página. En Word y Markdown las tablas salen con tabuladores y las listas con su número. En PowerPoint, en el orden del archivo |

### Descartado explícitamente
MediatR / CQRS (no hay escrituras que separar de lecturas) · Event sourcing · Repositorios sobre el filesystem · Fody · `DllImport` con marshalling clásico · `ReflectionBinding` en XAML · `.resx` con satellite assemblies · `ResourceManager`.

---

## 2. Arquitectura

```
                       ┌──────────────────────────┐
                       │  Tekium.Commander.Host   │  ejecutable, raíz de composición (Jab)
                       └────────────┬─────────────┘  único que ve adaptadores (FileSystem)
                                    │
                       ┌────────────▼─────────────┐
                       │  Tekium.Commander.App    │  Avalonia, MVVM, bindings compilados
                       └────────────┬─────────────┘
                                    │
                ┌───────────────────┼───────────────────┐
                │                   │                   │
     ┌──────────▼────────┐ ┌────────▼─────────┐ ┌───────▼──────────┐
     │ ...Operations     │ │ ...Core          │ │ ...Plugins       │  host ALC colectible
     │ cola de comandos  │ │ núcleo puro      │ │                  │
     └──────────┬────────┘ └──────────────────┘ └───────┬──────────┘
                │                                       │
                └───────────────┬───────────────────────┘
                                │
                   ┌────────────▼─────────────┐
                   │ ...Abstractions          │  IFileSystemProvider + unions
                   │ (contrato compartido)    │  ← lo cargan host y plugins
                   └────────────┬─────────────┘
                                │
        ┌───────────────────────┼───────────────────────┐
        │                       │                       │
 ┌──────▼───────┐      ┌────────▼────────┐     ┌────────▼────────┐
 │ FileSystem   │      │ Plugin.Archive  │     │ Plugin.Sftp     │
 │ local (OS)   │      │ zip / tar       │     │                 │
 └──────────────┘      └─────────────────┘     └─────────────────┘
```

### Búsqueda indexada — puerto ahora, motor en M7

`IFileIndex` se define junto al VFS; **no se implementa hasta M7**. Hasta entonces la búsqueda es recorrido directo.

```csharp
public interface IFileIndex
{
    ValueTask<IndexState> StateAsync(CancellationToken ct);
    IAsyncEnumerable<VfsPath> SearchAsync(IndexQuery q, CancellationToken ct);   // VfsPath: FileEntry no es autocontenido (ADR 0006)
    ValueTask ApplyAsync(ReadOnlyMemory<FsChange> changes, CancellationToken ct);
}
```

Candidato preferido: **TekiumDb**. B+Tree copy-on-write con MVCC es casi ideal para un índice que un hilo indexador
escribe mientras la UI lee sin bloquearse, y el cifrado en reposo no es peso muerto sino requisito: un índice con todos
los nombres de archivo del disco es un artefacto de privacidad serio.

**Condiciones que debe cumplir para quedarse con el puesto (se evalúan en M7, no antes):**

1. **Índice de subcadena** (trigramas o suffix array). La búsqueda de nombres es por subcadena y glob (`*.cs`,
   `informe`), no por prefijo ni por rango: un B+Tree solo da prefijo. Los índices de fecha y UUID v7 no aplican aquí.
2. **API sin reflection**, por source generator o mapeo manual, para no romper la invariante 1.
3. Gana o empata contra **SQLite FTS5** en la misma carga.

Las tres son aprobado/reprobado. **Si alguna falla, TekiumDb se descarta sin discusión** y TekiumCommander sigue con la
línea base; el resultado se vuelve un caso de rendimiento documentado para el propio motor. Esta app se juzga por
velocidad: ninguna consideración de reutilizar producto propio pesa contra una medición.

El índice HNSW no aplica: nadie busca archivos por similitud semántica. Búsqueda semántica de *contenido* sería otro
producto, fuera de alcance.

**Regla de oro:** `Abstractions` no referencia nada. `Core` solo referencia `Abstractions`. `App` no referencia ningún adaptador concreto — los recibe por DI.
Solo `Host`, la raíz de composición y el ejecutable, referencia adaptadores (ADR 0005). Los tres casos los verifica
`Architecture.Tests`.

### El puerto central

```csharp
public interface IFileSystemProvider
{
    string Scheme { get; }                       // "file", "zip", "sftp"
    FileSystemCapabilities Capabilities { get; }  // atributos, enlaces
    ValueTask<ListResult> ListAsync(VfsPath path, CancellationToken ct);
    ValueTask<ListResult> ListNamesAsync(VfsPath path, CancellationToken ct);      // 0.2, con implementación por defecto
    ValueTask<StatResult> StatAsync(VfsPath path, CancellationToken ct);           // 0.3
    ValueTask<OpenReadResult> OpenReadAsync(VfsPath path, CancellationToken ct);   // 0.3
}

// Opcionales (0.3, ADR 0013): implementarlas es declarar la capacidad. Cada método cambia una sola entrada.
public interface IWritableFileSystemProvider : IFileSystemProvider
{
    ValueTask<CreateFileResult> CreateFileAsync(VfsPath path, CancellationToken ct);   // nunca reemplaza
    ValueTask<CreateDirectoryResult> CreateDirectoryAsync(VfsPath path, CancellationToken ct);
    ValueTask<RenameResult> RenameAsync(VfsPath source, VfsPath target, RenameMode mode, CancellationToken ct);
    ValueTask<ResolveResult> ResolveAsync(VfsPath path, CancellationToken ct);       // ruta real, enlaces seguidos
    ValueTask<DeleteResult> DeleteAsync(VfsPath path, CancellationToken ct);
    ValueTask<CopyFileResult> CopyFileAsync(VfsPath source, VfsPath target, ICopyProgress progress, CancellationToken ct); // por defecto
}
public interface ITrashFileSystemProvider : IFileSystemProvider { /* TrashAsync, RestoreAsync */ }

public union ListResult(Listed, Incomplete, NotFound, NotADirectory, Denied, Failed, Cancelled);
```

Quien recibe `Listed`/`Incomplete` es dueño del `DirectoryListing` y lo desecha (ADR 0006). La cancelación es un caso
(`Cancelled`), no una excepción.

Los módulos (internos y plugins) aportan proveedores por el mismo contrato:

```csharp
public interface ITekiumModule { string Id { get; } void Register(IModuleRegistry registry); }
public union RegistrationResult(Registered, SchemeTaken);
```

Nada lanza `NotSupportedException`: la UI pregunta antes de ofrecer la acción. Escribir y la papelera se declaran
implementando la interfaz opcional; `FileSystemCapabilities` queda para rasgos más finos (atributos, enlaces).

### Resultados como unions

```csharp
// Cada caso es un tipo propio (readonly record struct, un archivo por tipo); la union los enumera.
public readonly record struct Copied(long Bytes);
public readonly record struct AlreadyExists(VfsPath Path);
public readonly record struct Locked(VfsPath Path, int? HoldingPid);
public readonly record struct Failed(VfsPath Path, int NativeErrorCode);

public union CopyFileResult(Copied, AlreadyExists, NotFound, NotAFile, Denied, Locked, NoSpace, InvalidName, Failed, Cancelled);
// Conflictos y omisiones son conceptos del motor (Operations), no del proveedor: ADR 0013.
```

Sintaxis verificada con el SDK 11.0.100 (ver ADR 0004). Nunca una rama `_` en un `switch` sobre una union.

El `switch` exhaustivo obliga a manejar cada caso. Elimina el bug más común de un gestor de archivos: la operación masiva que muere a la mitad por una excepción no prevista.

---

## 3. Estructura de la solución

```
TekiumCommander.slnx
global.json                    # SDK 11.0.100 fijado + runner MTP
Directory.Build.props          # TFM, analizadores, runtime-async, reglas comunes
Directory.Packages.props       # versiones centralizadas (CPM)
.editorconfig                  # estilo, aplicado en build
src/
  Tekium.Commander.Abstractions/   # contrato: IFileSystemProvider, VfsPath, unions. Sin dependencias
  Tekium.Commander.Core/           # puro: rutas, wildcards, orden, política de conflictos, state machine
  Tekium.Commander.FileSystem/     # adaptador local + P/Invoke por SO (LibraryImport)
  Tekium.Commander.Operations/     # motor: cola, progreso, cancelación, undo
  Tekium.Commander.Plugins/        # host: AssemblyLoadContext colectible, descubrimiento, aislamiento
  Tekium.Commander.App/            # Avalonia: vistas, viewmodels, temas, atajos (biblioteca)
  Tekium.Commander.Host/           # ejecutable y raíz de composición (Jab); único que ve adaptadores
  Tekium.Commander.Localization.Generator/  # source generator: lang/en.po → miembros de Strings (netstandard2.0)
lang/
  en.po                            # fuente de verdad de las claves
  es.po
plugins/
  Tekium.Commander.Plugin.Archive/
  Tekium.Commander.Plugin.Sftp/
tests/
  Directory.Build.props              # importa el raíz; solo suprime CS1591
  Tekium.Commander.Architecture.Tests/ # grafo de proyectos de §2 (desde M0) + guarda de XAML: literales y RTL (desde M2)
  Tekium.Commander.Abstractions.Tests/ # listado por bloques, contrato
  Tekium.Commander.App.Tests/          # view models, catálogos, y ventana real en Avalonia headless (teclado, RTL, capturas)
  Tekium.Commander.Core.Tests/
  Tekium.Commander.FileSystem.Tests/   # por SO, con filesystem en memoria + temp reales
  Tekium.Commander.Benchmarks/         # BenchmarkDotNet, con presupuestos que fallan el build
assets/icons/
docs/adr/
```

### `Directory.Build.props` (base)

```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <AnalysisLevel>latest-all</AnalysisLevel>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
    <Features>$(Features);runtime-async=on</Features>
  </PropertyGroup>
</Project>
```

Las propiedades AOT/trim de abajo se aplican desde el mismo archivo, condicionadas al nombre del proyecto.

En `Abstractions`, `Core`, `FileSystem` y `Operations`, además:

```xml
<IsAotCompatible>true</IsAotCompatible>
<EnableTrimAnalyzer>true</EnableTrimAnalyzer>
<EnableSingleFileAnalyzer>true</EnableSingleFileAnalyzer>
```

No publicamos AOT, pero los analizadores prohíben en build toda reflexión y todo patrón no trimeable. Es la disciplina de D8 hecha regla de compilación. `App`, `Plugins` y `Host` quedan fuera de esa marca.

**Nunca** `InvariantGlobalization=true`: la ordenación de nombres de archivo depende de la cultura.

### Publicación

```xml
<PublishReadyToRun>true</PublishReadyToRun>
<PublishReadyToRunComposite>true</PublishReadyToRunComposite>
<TieredPGO>true</TieredPGO>
```

El composite exige autocontenido: `Host` declara `SelfContained` y `UseCurrentRuntimeIdentifier`, así que
`dotnet publish src/Tekium.Commander.Host -c Release` publica para la máquina actual. El empaque por SO llega en M6.

Trimming parcial: el host no se puede trimear agresivo mientras cargue plugins que referencian tipos del contrato.

---

## 4. Rendimiento: dónde se decide de verdad

El 90 % del rendimiento percibido está en listar un directorio grande. El resto es ruido comparado con eso.

1. **`FileSystemEnumerator<T>`**, nunca `Directory.GetFiles` ni `EnumerateFileSystemInfos`. Proyectar directo a un `readonly record struct FileEntry` sin asignar un objeto por entrada.
2. **`ArrayPool<byte>`** para los buffers de copia; **`RandomAccess`** sobre `SafeFileHandle` para la transferencia.
3. **Spans** para toda manipulación de rutas (`ReadOnlySpan<char>`, `string.Create`). Cero `Path.Combine` en bucles.
4. **Nada de LINQ** dentro de bucles por ítem (orden, filtro, columnas). Interfaces en los bordes, código concreto y monomórfico adentro.
5. **Virtualización real** en la UI: el panel nunca enlaza 300 000 filas; fuente de datos indexada y plana.
6. Una llamada virtual al puerto cuesta nanosegundos contra una syscall de microsegundos: **la abstracción del VFS es gratis**. El costo está en los bucles, no en las interfaces.

### Presupuestos (fallan el build si se exceden)

| Escenario | Presupuesto | Medido (macOS, Apple Silicon, R2R) | Cómo |
|---|---|---|---|
| Listar 100 000 entradas (local, SSD) | < 200 ms hasta primer render | M1: 94 ms el listado, ~160 ms navegar → frame; Linux (contenedor) 139 ms el listado. **M2** (con orden y filtro, ADR 0011). Directorio recién creado: listado 94–99 ms, listar + ordenar 115–121 ms (presupuesto derivado 140 ms), navegar → frame 160–176 ms. **Sin vnodes vivos** (primera visita): listado ~232 ms, listar + ordenar ~257 ms (**no cumple**). Con nombres primero (ADR 0012): navegar → frame con nombres 99–103 ms, listado completo en pantalla a los 378–389 ms; `NamesAndSort100k` 72,5 ms; tras el contrato 0.4 (`VfsPath` con contenedor) 71,0 ms y `List100k` 228,7 ms sin vnodes vivos, sin regresión. **El primer render es el vistazo con nombres** (presupuesto derivado 140 ms en `NamesAndSort100k`); el listado completo se informa sin presupuesto | Benchmarks (aserción `NamesAndSort100k`; `List100k` y `ListAndSort100k` informativos) + `FirstRenderProbe` |
| Asignaciones al listar 100 000 entradas | < 8 MB | macOS 5,17 MB / Linux 4,93 MB en frío; 2,5 KB en caliente | Benchmarks (aserción, proceso nuevo) |
| Arranque en frío hasta panel usable | < 400 ms | M1: home ~260 ms; 100 000 entradas 365–490 ms; primera ejecución tras publicar 1,0–1,9 s (causa no determinada). **M2** (dos paneles uno tras otro; el izquierdo empieza a listar en `Main`, ADR 0011): home ~281 ms; 100 000 entradas 290–302 ms recién creado (primera corrida 358 ms), 345–440 ms sin vnodes vivos. **M3** (con la cola de operaciones y los diálogos registrados): home 286–296 ms con vnodes vivos (corridas repetidas); primera ejecución tras publicar 1,08 s. **M4**: con el plugin de archivos, cargado después del primer frame, el arranque no cambia (276–293 ms contra 281–289 ms sin `plugins/`, carpeta de 2 archivos; ADR 0018) | `FirstRenderProbe` (manual) |
| Copia de 1 GB en un archivo | ≥ 85 % del throughput de `cp` nativo | **M3**, mismo volumen, origen en caché (recién escrito o leído), sin `fsync` en ninguno de los dos lados: el mejor caso. macOS (APFS): motor 166–175 ms (mediana de 7), `cp` 313–325 ms → **183–195 %**; la causa de que `cp` sea más lento no se investigó. Linux arm64 (contenedor del SDK, overlay): motor 179 ms, `cp --reflink=never` 183 ms → **102 %** | Benchmarks (aserción `Copy1GB`, `--only Copy1GB`) |
| Buscar archivos (Alt+F7), 200 000 archivos en 4 200 carpetas, árbol en caché | Nombre: ≥ 2× la velocidad de `find -name`; texto: ≥ 2× la de `grep -rlF` | macOS: nombre 87 ms contra 322 ms de `find` (**3,7×**); texto 1,74 s contra 5,43 s de `grep` (**3,1×**). Primera visita, informativo: nombre 566–619 ms contra 1,85 s de `find`; texto 2,9–4,1 s contra ~23 s. `/usr` real: 275 ms contra 782 ms, mismos resultados. Solo se verifica en macOS (ADR 0059) | Benchmarks (aserción `Search`, `--only Search`) |

`Copy1GB` mide a mano, no con BenchmarkDotNet: una ronda de calentamiento que además compara byte a byte las dos
copias, y 7 rondas que alternan quién va primero, con `sync` sin cronometrar entre ellas; cuenta el cociente de las
medianas. Cada ronda se valida (operación completa, un archivo, mismo tamaño, `cp` con código 0) antes de contar: una
copia que falla rápido pasaría cualquier presupuesto. Corre por el motor completo (`OperationRunner`), como F5. En
Linux se compara con `cp --reflink=never`: un clon no es una copia. En una corrida completa va al final, porque su
gigabyte de caché desplaza el estado del directorio de listado. Sin medir (y con código 1): compilación Debug, Windows
(sin `cp`) o menos de 3 GB libres. Deja `source.bin` de 1 GB en el temporal (`TEKIUM_COPY_DIR` para moverlo).
Verificado que detecta una regresión: con un búfer de 4 KB el motor cae al 26,7 % y la corrida termina con código 1.

Los dos primeros son aserciones en `tests/Tekium.Commander.Benchmarks` (código de salida 1). El de primer render y el
de arranque se miden en la app real: `TEKIUM_EXIT_AFTER_FIRST_RENDER=1 TekiumCommander <ruta>`. Queda sin explicar
la primera ejecución de un binario recién publicado (1,0–1,9 s en M1). **En macOS, listar depende de si los archivos del
directorio tienen vnodes vivos** (ADR 0011): `getattrlistbulk` va de ~92 a ~230 ms sobre el mismo directorio, y `readdir` se
mantiene en ~44 ms. Nombres primero (ADR 0012) deja el primer render de 100 000 entradas en ~100 ms aun
en primera visita. Sin decisión tomada: si el presupuesto se refiere a ese primer vistazo, o al listado completo.

---

## 5. Hitos

| Hito | Contenido | Hecho cuando |
|---|---|---|
| **M0 — Andamiaje** ✅ | Solución, `Directory.Build.props`, CPM, CI, ventana Avalonia vacía con bindings compilados | `dotnet build` limpio con `TreatWarningsAsErrors` |
| **M1 — Enumeración** ✅ | `IFileSystemProvider` local, `FileEntry` struct, panel virtualizado, benchmark con presupuesto | 100 000 entradas listadas dentro del presupuesto |
| **M2 — Navegación + i18n** ✅ | Dos paneles, teclado completo (Tab, F-keys, barra de ruta), orden y filtro, historial. Motor de localización, `en` + `es`, cambio en caliente | Usable para navegar sin ratón; alternar idioma sin reiniciar |
| **M3 — Operaciones** ✅ | Cola de comandos: copiar, mover, borrar, crear carpeta. Conflictos, progreso, cancelación, undo | Copia masiva con conflictos resuelta sin perder ningún archivo |
| **M4 — VFS plugins** ✅ | Host ALC colectible + plugin de archivos ZIP/TAR | Entrar a un `.zip` como si fuera carpeta; descargar el plugin sin fugas |
| **M5 — Remoto** ✅ | Plugin SFTP | Copiar entre local y remoto con la misma cola |
| **M6 — Empaque** | `.app` firmado, `.msi`/portable, AppImage y `.deb`. Íconos por SO | Instalable en las tres plataformas |
| **M7 — Búsqueda indexada** *(condicional)* | Indexador por SO (USN journal / FSEvents / fanotify), reconciliación tras pérdida de eventos, dos backends medidos | Buscar en todo el disco < 100 ms con índice caliente, y el índice sobrevive 24 h de uso sin desincronizarse |

**M7 solo se hace si M5 demuestra que el recorrido directo no alcanza.** La parte difícil no es almacenar, es invalidar:
los tres SO pierden eventos bajo carga y necesitan re-escaneo de reconciliación. Eso es el 80 % del trabajo y no lo
resuelve ningún motor de base de datos.

---

### Decidido en M1: raíz de composición

`Tekium.Commander.Host` (opción a), con Jab y módulos por `ITekiumModule`. Ver ADR 0005.

---

## 6. Pruebas

- **TDD estricto en `Core`**: resolución de rutas, matching de wildcards, política de conflictos, máquina de estados de la transferencia. Es código puro y determinista; ahí el test primero rinde.
- **`FileSystem`**: no TDD. Un filesystem en memoria como implementación del puerto para los casos lógicos, más una suite pequeña de integración ejecutada **en los tres SO en CI**. Los casos obligatorios: enlaces simbólicos y hard links, rutas > 260 caracteres en Windows, nombres que solo difieren en mayúsculas en APFS, archivos abiertos por otro proceso, permisos denegados a media operación, unidad desconectada durante una copia.
- **Benchmarks**: BenchmarkDotNet en CI con los presupuestos de la sección 4 como aserciones.
- **UI**: la lógica vive en los ViewModels y se testea sin Avalonia. Desde M2, además, la ventana real corre en Avalonia
  headless: teclado (Tab, Enter, Backspace, Alt+flechas), RTL y cambio de idioma en caliente. Con
  `TEKIUM_SNAPSHOT_DIR=<dir>` guarda capturas PNG del frame.

---

## 7. Internacionalización

`en` es el idioma por defecto y la fuente de verdad de las claves; `es` entra desde M2. El diseño está hecho para que un
tercer idioma no requiera tocar código.

### Clave compile-time, catálogo runtime

- Un **source generator** lee los `.po` base y emite una clase estática con una propiedad por clave. Tipado, verificado en
  build, cero reflection: una clave inexistente no compila.
- Los **textos** se cargan de `lang/<cultura>.po` en disco al arrancar, no de ensamblados satélite.
  Agregar un idioma = soltar un archivo. Sin recompilar, sin firmar, sin instalador nuevo.
- Formato **`.po` (gettext)**: los traductores ya usan Poedit, y trae pluralización CLDR de serie.

### Pluralización
Obligatoria desde el primer mensaje con conteo. Español e inglés tienen 2 formas, pero ruso 3, polaco 4 y árabe 6, y esta
app muestra conteos por todos lados (seleccionados, copiados, restantes, conflictos). Prohibido `if (n == 1)` y
`string.Format` a mano para cantidades.

### Cambio en caliente
`Strings` (generado) es observable: al cambiar de idioma notifica el objeto completo y los bindings compilados se
reevalúan; los textos con argumentos o plurales los recalculan los view models con `LanguageChanged`. No se capturan
strings en constructores de ViewModel. Reemplaza al `ILocalizer` con indexador que se planeó: ver ADR 0010.

### RTL
Todo layout usa `FlowDirection` y márgenes lógicos. **Prohibido** `HorizontalAlignment="Left"`/`"Right"` y márgenes
asimétricos hardcodeados en XAML. Revisable con un test que recorre los XAML.

### Qué NO se traduce
Atajos de teclado (F5 es copiar en todos los idiomas: es memoria muscular de Total Commander), nombres de archivo y rutas,
esquemas del VFS (`file`, `zip`, `sftp`), claves de configuración, logs.

### Cultura y formato
Formato regional del SO (`CurrentCulture`) para orden, números y fechas; el idioma de la interfaz va aparte (ADR 0009).
Anulable en configuración más adelante. Afecta orden de nombres (ver §3: nunca
`InvariantGlobalization`), fechas, separadores y tamaños. Ojo: Windows etiqueta 1024 bytes como KB y macOS usa 1000 —
seguir la convención del SO anfitrión, no una global.

### Plugins
Cada plugin trae su propio catálogo, resuelto por su namespace. Un plugin de terceros debe poder incluir su `es.po` sin
tocar el núcleo.

---

## 8. Riesgos

| Riesgo | Mitigación |
|---|---|
| Fuga de `AssemblyLoadContext` (plugin no se descarga) | El contrato va en un ensamblado **compartido** host↔plugin, nunca duplicado. Test que fuerza descarga y verifica colección |
| El VFS se diseña tarde y no abstrae lo suficiente | M1 ya implementa el puerto, aunque solo exista el proveedor local |
| Divergencia de comportamiento entre SO | Suite de integración en los tres desde M1, no al final |
| El scope crece (editor, visor, terminal integrada) | Fuera de alcance hasta M6. Van como plugins después |
| Acoplar TekiumCommander a TekiumDb, ambos nuevos y críticos en rendimiento | `IFileIndex` como puerto + línea base SQLite: si algo va lento se sabe cuál de los dos es |
| El índice se desincroniza del disco y la búsqueda miente | Reconciliación periódica y al arrancar; la UI marca el índice como frío mientras reconcilia |
| Texto hardcodeado se cuela en XAML o ViewModels | Analizador/test que falla el build ante literales visibles al usuario fuera del catálogo |
| Layout se rompe con idiomas largos (alemán) o RTL | `es` desde M2 ya estira las etiquetas; pseudo-locale de prueba con textos 40 % más largos |

---

## 9. Identidad visual

Íconos en `assets/icons/`. Dirección: dos paneles blancos que recortan el fondo, dejando un canal en forma de `>` — el prompt de comando en espacio negativo. Gradiente cian → morado en diagonal, heredado de la marca Tekium.

| Archivo | Uso |
|---|---|
| `icon.svg` | Maestro 512×512. Origen de `.icns`, `.ico` y hicolor, en todos los tamaños (ADR 0025) |
| `icon-mono.svg` | Barra de menús de macOS, bandeja, fondos con ruido |
| `logo-horizontal.svg` | README, sitio, pantalla "Acerca de" |

**Tokens de color**

| Token | Hex | Uso |
|---|---|---|
| `TcAccent` | `#22D3EE` | Panel activo, foco |
| `TcAccentDeep` | `#0E8FA8` | Cian sobre fondo claro |
| `TcTarget` | `#8B5CF6` | Panel destino |
| `TcTargetDeep` | `#7C3AED` | Cierre del gradiente |
| `TcInk` | `#16171D` | Fondo de paneles |
| `TcSurface` | `#1C1D24` | Superficie elevada |
| `TcPaper` | `#F7F8FA` | Tema claro |
| `TcPanel` | `#1A1B22` | Capa de paneles y franjas (ADR 0027) |
| `TcField` | `#121319` | Cajas de texto dentro de un panel |
| `TcHairline` | `#2A2C37` | Líneas finas, borde del panel inactivo |
| `TcMark` | `#FF8585` | Filas marcadas y su conteo, en rojo como en Total Commander: 4,5:1 también sobre el cursor (ADR 0050) |

Tipografía: Space Grotesk (marca, 300 + 700), Inter (interfaz y nombres), OpenMono (rutas y tamaños, incluida en la
app, Regular + SemiBold; ADR 0027). Sin ligaduras ni sustituciones contextuales: un nombre se dibuja como está escrito.

Aspecto (ADR 0027): capas planas, radio 10 en paneles y 6 en filas y controles, líneas finas, cursor como píldora
traslúcida (cian en el panel activo, gris en el otro). Sin sombras, desenfoque ni transiciones; fila de 22 px. La configuración (ADR 0028) permite
esquinas rectas, filas de 20 o 26 px y una ventana translúcida o desenfocada; nada de eso está activado por defecto.
