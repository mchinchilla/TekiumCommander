<p align="center">
  <img src="assets/icons/icon.svg" width="112" alt="">
</p>

<h1 align="center">TekiumCommander</h1>

<p align="center">
  <strong>Un gestor de archivos de doble panel, rápido y pensado para el teclado, para macOS, Windows y Linux.</strong>
</p>

<p align="center">
  <a href="https://github.com/mchinchilla/TekiumCommander/actions/workflows/ci.yml"><img src="https://github.com/mchinchilla/TekiumCommander/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-11-512BD4" alt=".NET 11">
  <img src="https://img.shields.io/badge/UI-Avalonia-8B44AC" alt="Avalonia">
  <img src="https://img.shields.io/badge/plataformas-macOS%20%7C%20Windows%20%7C%20Linux-2EA0C4" alt="Plataformas">
</p>

<p align="center">
  <a href="README.md">English</a> · <b>Español</b>
</p>

---

TekiumCommander sigue el modelo clásico de dos paneles: una carpeta a cada lado, las teclas de función abajo, y todo
se puede hacer sin el ratón. Está escrito en .NET 11 y Avalonia, y se juzga por su velocidad: una carpeta con 100 000
entradas aparece en pantalla en una décima de segundo.

**[Descargar](https://github.com/mchinchilla/TekiumCommander/releases/latest)** ·
**[Guía de uso](https://github.com/mchinchilla/TekiumCommander/wiki/Inicio)** ·
[Atajos de teclado](https://github.com/mchinchilla/TekiumCommander/wiki/Atajos-de-teclado)

## Descargar

Descarga la última versión desde la [página de Releases](https://github.com/mchinchilla/TekiumCommander/releases/latest).
Cada versión trae:

| Sistema | Archivos |
|---|---|
| macOS 14 o posterior | Un instalador `.pkg` universal, que instala automáticamente la versión para Apple Silicon o para Intel; además, un `.zip` (la aplicación, para arrastrarla a cualquier carpeta) y un `.pkg` para Apple Silicon |
| Windows | `Setup.exe` (instala por usuario, sin permisos de administrador) y un `.zip` portable, para x64 y Arm64 |
| Linux | Un `.AppImage` para x64 y arm64 |

Las versiones las arma GitHub Actions cada vez que se sube una etiqueta de versión (`v*`). Las copias instaladas se
actualizan solas desde las Releases de GitHub: buscan como mucho una vez al día, descargan en segundo plano e instalan
al reiniciar o al salir. La búsqueda se puede apagar en Configuración.

**Primera apertura en macOS.** Los paquetes están firmados ad hoc, sin notarizar, así que macOS bloquea la aplicación
la primera vez. Ábrela, cierra el aviso y ve a **Ajustes del Sistema › Privacidad y seguridad** y pulsa **Abrir
igualmente**. O, en la Terminal: `xattr -dr com.apple.quarantine /Applications/TekiumCommander.app`.

**En Windows** los paquetes todavía no tienen firma de código: si SmartScreen detiene el instalador, elige **Más
información › Ejecutar de todas formas**.

Las instrucciones paso a paso para cada sistema están en la página
[Instalación](https://github.com/mchinchilla/TekiumCommander/wiki/Instalacion) de la wiki.

## Lo esencial

- **Dos paneles, teclado primero.** Tab cambia de panel, y cada panel tiene pestañas que se recuerdan entre sesiones.
  F5–F8 copian, mueven, crean y borran; Mayús+F6, F2 o el botón Renombrar de la barra renombran. Se marcan archivos con Insert, Espacio o Mayús+flechas (Espacio sobre una carpeta además calcula su tamaño), o un grupo entero por patrón con + (y se desmarca con −); * invierte y Ctrl/⌘+A marca todo. Al escribir un nombre,
  el cursor salta a ese archivo. También hay filtro de la vista e historial para ir atrás y adelante. Enter abre un
  archivo con su aplicación de siempre. Lo que cambia en el disco por otro programa aparece solo en el panel.
- **Favoritos.** Ctrl/⌘+D abre tus lugares favoritos (carpetas, servidores, dentro de archivos comprimidos) como un
  menú y guarda la carpeta actual. La barra de favoritos, delgada, se activa en Configuración o con clic derecho en la
  franja superior: clic abre un favorito, clic central lo abre en una pestaña nueva, se arrastran para ordenarlos y con
  clic derecho se renombran, se apuntan a otra carpeta, se mueven o se quitan.
- **Una sola cola de operaciones.** Copiar, mover, borrar y crear carpetas, con progreso, cancelación, resolución de
  conflictos y deshacer. Una copia masiva con conflictos nunca pierde un archivo.
- **Comparar por contenido.** Ctrl/⌘+Mayús+D compara dos archivos byte a byte, en el disco, dentro de un archivo
  comprimido o por SFTP, y dice si son idénticos o desde qué byte difieren. Dos archivos de texto distintos se abren
  lado a lado, con las líneas que cambiaron marcadas; F8 y Mayús+F8 van de una diferencia a otra.
- **Comparar directorios.** Mayús+F2, como en Total Commander, marca en los dos paneles los archivos que están en un
  solo lado y el más nuevo de cada par, listos para copiar con F5. Alt+Mayús+F2 además lee los archivos del mismo
  tamaño y deja sin marcar los idénticos.
- **Archivos comprimidos como carpetas.** Con Enter sobre un `.zip`, `.7z`, `.rar`, `.tar`, `.tar.gz`, `.tar.bz2` o
  `.tar.xz` se recorre como un directorio. Alt+F5 empaqueta la selección en zip, tar, tar.gz o tar.bz2, Alt+F9
  desempaqueta y Alt+Mayús+F9 prueba si un archivo está dañado. En macOS, al empaquetar se pueden dejar fuera los
  `.DS_Store`, `__MACOSX` y archivos `._`.
- **Remoto por SFTP.** Conexiones guardadas (Ctrl/⌘+F) y los hosts de tu `~/.ssh/config`, con sus claves; agente
  SSH y verificación de claves de host. Al copiar muchos archivos pequeños hace hasta 16 transferencias a la vez, así
  que en enlaces con mucha latencia supera al cliente de OpenSSH. Mientras un servidor está en uso, un botón sobre los
  paneles lo muestra, y Desconectar (ahí o en la ventana Conexiones) cierra la sesión, olvida su contraseña y lleva a
  la carpeta personal los paneles que estaban en él.
- **Visores.** F3 muestra cualquier archivo de texto, se llame como se llame, imágenes (PNG, JPEG, GIF, BMP, WebP, ICO)
  derechas y ajustadas a la ventana, documentos PDF dibujados con PDFium, documentos de Word (`.docx`) como texto
  con formato ajustado a la ventana, Markdown (`.md`) con formato, con sus títulos, listas, tablas, código y las
  imágenes que tiene al lado, libros de cálculo (`.xlsx`) como hojas, con cada valor en el formato que dice el libro y
  en el idioma del usuario, y presentaciones (`.pptx`) diapositiva por diapositiva, con su tema, formas, tablas,
  imágenes y notas. Un archivo grande de texto muestra su primera pantalla sin leerse entero, en disco, dentro de un
  archivo comprimido o por SFTP.
- **Plugins.** Los archivos comprimidos, SFTP y los visores son plugins. Se cargan después del primer cuadro y se descargan sin
  dejar rastro.
- **Hecho para cualquier idioma.** Los catálogos son archivos gettext `.po`. Los plurales siguen las reglas de CLDR, el
  idioma cambia sin reiniciar, las vistas están listas para escrituras de derecha a izquierda y agregar un idioma no
  requiere recompilar. Incluye inglés y español.
- **Aspecto moderno y sobrio.** Material sólido, translúcido o desenfocado, esquinas y densidad de filas ajustables,
  una barra de herramientas opcional y una fuente monoespaciada para rutas y tamaños.
- **Se actualiza solo.** Instaladores para cada sistema con actualizaciones en segundo plano desde las Releases de
  GitHub, hechos con Velopack.

## Documentación

La **[guía de uso](https://github.com/mchinchilla/TekiumCommander/wiki/Inicio)** (en español e inglés) explica cómo
instalar la aplicación y usar cada función: los paneles, las pestañas, las operaciones con archivos, los archivos
comprimidos, los visores, los servidores SFTP, la configuración, los idiomas y preguntas frecuentes.

## Teclado

Lo básico. En macOS, ⌘ reemplaza a Ctrl y Alt es la tecla ⌥ Opción. La
[lista completa](https://github.com/mchinchilla/TekiumCommander/wiki/Atajos-de-teclado), con los visores, está en la
wiki.

| Tecla | Acción |
|---|---|
| Tab | Cambiar de panel |
| Enter | Abrir una carpeta o un archivo comprimido; los demás archivos se abren con su aplicación |
| Retroceso | Subir un nivel |
| Alt+← · Alt+→ | Atrás · Adelante |
| Insert / Mayús+↑↓ | Marcar entradas |
| Espacio | Marcar la entrada; sobre una carpeta, además muestra su tamaño |
| Alt+Mayús+Intro | Mostrar el tamaño de todas las carpetas (Opción+Mayús+Intro en un Mac) |
| + · − | Marcar · desmarcar por patrón (`*.jpg;*.png`) |
| * · Ctrl/⌘+A | Invertir marcas (archivos y carpetas) · Marcar todo |
| *Escribir un nombre* | Saltar a la entrada que coincide |
| F3 | Ver el archivo bajo el cursor |
| F5 · F6 | Copiar · Mover |
| Mayús+F6 · F2 | Renombrar la entrada bajo el cursor (también hay botón en la barra) |
| F7 · F8 | Nueva carpeta · Enviar a la papelera (también Supr en Windows y Linux, ⌘⌫ en macOS) |
| Mayús+F8 | Borrar definitivamente (también Mayús+Supr en Windows y Linux, ⌘⌥⌫ en macOS) |
| Ctrl/⌘+Z | Deshacer |
| Alt+F5 · Alt+F9 | Empaquetar · Desempaquetar |
| Alt+Mayús+F9 | Probar archivos comprimidos |
| Ctrl/⌘+Mayús+D | Comparar dos archivos por contenido (dos marcados, o uno en cada panel); los de texto, lado a lado |
| Mayús+F2 | Comparar directorios: marca los archivos de un solo lado o más nuevos |
| Alt+Mayús+F2 | Comparar directorios por contenido: lo mismo, leyendo los archivos del mismo tamaño |
| Ctrl/⌘+R | Recargar (el disco local ya se actualiza solo; útil en SFTP y unidades de red) |
| Ctrl/⌘+D | Favoritos (abrir uno o guardar la carpeta actual) |
| Ctrl/⌘+F | Conexiones (servidores SFTP guardados y los hosts de `~/.ssh/config`) |
| Ctrl/⌘+T · Ctrl/⌘+W | Pestaña nueva · Cerrar pestaña (o la × de la pestaña, o clic con el botón central). Con varias pestañas, un doble clic en la parte libre de la tira también abre una; se arrastran para ordenarlas o pasarlas al otro panel |
| Ctrl+Tab · Ctrl+Mayús+Tab | Pestaña siguiente · anterior |
| Ctrl/⌘+, | Configuración |
| F10 | Salir |

## Rendimiento

La velocidad se mide, no se supone. Cada presupuesto de esta tabla es una aserción de la suite de benchmarks, y una
regresión hace fallar la corrida.

| Escenario | Presupuesto | Medido (Apple Silicon) |
|---|---|---|
| Primer render de una carpeta de 100 000 entradas | < 200 ms | ~100 ms, aun en primera visita |
| Memoria asignada al listar 100 000 entradas | < 8 MB | ~5 MB |
| Arranque en frío hasta un panel usable | < 400 ms | ~290 ms |
| Copia de un archivo de 1 GB | ≥ 85 % de `cp` nativo | 183–195 % |
| 100 archivos pequeños por SFTP a +50 ms de latencia | — | 8,1 s, contra 16,7 s de OpenSSH |

Las condiciones y el método de cada medición están en [PLAN.md §4](PLAN.md).

## Compilar desde el código

Para compilarla y ejecutarla tú mismo necesitas el [SDK de .NET 11](https://dotnet.microsoft.com/download) (la versión está fijada en `global.json`).

```bash
git clone https://github.com/mchinchilla/TekiumCommander.git
cd TekiumCommander
dotnet run --project src/Tekium.Commander.Host            # opcionalmente seguido de una ruta
```

Una copia ejecutada o publicada así no se actualiza sola; solo lo hacen los paquetes publicados.

| Tarea | Comando |
|---|---|
| Compilar (los warnings son errores) | `dotnet build` |
| Correr toda la suite de pruebas | `dotnet test` |
| Correr los benchmarks y sus presupuestos | `dotnet run -c Release --project tests/Tekium.Commander.Benchmarks` |
| Publicar (ReadyToRun composite) | `dotnet publish src/Tekium.Commander.Host -c Release` |
| Empaquetar para macOS (`.app`, `.zip`, `.pkg`) | `packaging/macos/build.sh [arm64\|x64]` |
| Empaquetar para Windows (instalador y portable) | `packaging/windows/build.sh [x64\|arm64]` |
| Empaquetar para Linux (AppImage) | `packaging/linux/build.sh [x64\|arm64]` |

## Arquitectura

```
Host ─── raíz de composición (Jab): el único proyecto que conoce adaptadores concretos
 ├─ App          vistas y view models de Avalonia, solo con bindings compilados
 ├─ Operations   cola de comandos: progreso, cancelación, conflictos, deshacer
 ├─ Core         lógica pura y determinista: orden, filtro, columnas
 ├─ FileSystem   adaptador local: listado nativo por bloques, papelera, copias con RandomAccess
 ├─ Plugins      host de AssemblyLoadContext colectible
 └─ Abstractions el contrato compartido: IFileSystemProvider, resultados como unions
plugins/ ─ Archivos comprimidos (ZIP, TAR, 7z, RAR) · SFTP · Visor de texto · Visor de imágenes · Visor de PDF · Visor de Word · Visor de hojas de cálculo · Visor de presentaciones · Visor de Markdown
```

Hay reglas que se cumplen en todo el código, y las verifican analizadores y pruebas de arquitectura:

- **Sin reflection en tiempo de ejecución** en el núcleo. La inyección de dependencias, JSON, MVVM y P/Invoke salen de
  generadores de código, y los proyectos del núcleo son compatibles con AOT.
- **Los resultados esperados de I/O son valores, no excepciones.** "Bloqueado", "denegado", "conflicto" y "no
  encontrado" son casos de unions de C# 15, y todo `switch` sobre ellos debe ser exhaustivo.
- **Sin asignaciones por ítem en las rutas calientes.** Se usan structs, spans, `ArrayPool` y
  `FileSystemEnumerator<T>`; nada de LINQ.
- **Runtime-async en toda la solución**, y ningún texto visible al usuario fuera del catálogo de idiomas.

Cada decisión de arquitectura queda escrita, con su razón, en [`docs/adr`](docs/adr) y resumida en [PLAN.md](PLAN.md).

## Hoja de ruta

| Hito | Estado |
|---|---|
| M0 Andamiaje · M1 Enumeración · M2 Navegación e i18n | ✅ |
| M3 Operaciones · M4 Plugins de VFS · M5 SFTP | ✅ |
| M6 Empaque y actualizaciones en los tres sistemas | En curso |
| M7 Búsqueda indexada | Solo si la búsqueda directa no alcanza |

## Contribuir

Los issues y pull requests son bienvenidos. Antes de proponer un cambio de arquitectura, lee [PLAN.md](PLAN.md) y los
ADR. Los presupuestos de rendimiento nunca se suben para que el build pase: una regresión se investiga. Para agregar un
idioma basta con crear `lang/<cultura>.po`, sin tocar código (ver
[Idiomas](https://github.com/mchinchilla/TekiumCommander/wiki/Idiomas) en la wiki).

## Licencia

[MIT](LICENSE). Los componentes de terceros conservan sus licencias, que van en la carpeta `licenses` de cada
paquete.

<p align="center"><sub>Parte de la familia de productos Tekium.</sub></p>
