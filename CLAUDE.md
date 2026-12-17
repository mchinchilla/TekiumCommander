# TekiumCommander — instrucciones para Claude Code

Gestor de archivos de doble panel en Avalonia / .NET 11, multiplataforma.
Lee `PLAN.md` antes de proponer cambios de arquitectura; las decisiones ya tomadas están ahí con su razón.

## Setup de sesión (una sola vez por máquina)

Este proyecto usa los skills oficiales de .NET: <https://github.com/dotnet/skills>

```
/plugin marketplace add dotnet/skills
/plugin install dotnet@dotnet-agent-skills
/plugin install dotnet11@dotnet-agent-skills
/plugin install dotnet-test@dotnet-agent-skills
/plugin install dotnet-msbuild@dotnet-agent-skills
/plugin install dotnet-nuget@dotnet-agent-skills
/plugin install dotnet-diag@dotnet-agent-skills
```

Reiniciar Claude Code para que carguen. `/skills` lista lo disponible, `/agents` los agentes.
Actualizar con `/plugin update <plugin>@dotnet-agent-skills`.

Por qué esos seis: `dotnet` (LSP de C#, lo básico), `dotnet11` (unions y runtime-async, que este proyecto usa de lleno),
`dotnet-test`, `dotnet-msbuild` (el build tiene reglas estrictas y los fallos hay que diagnosticarlos bien),
`dotnet-nuget` (CPM) y `dotnet-diag` (este proyecto se juzga por rendimiento).
No instalar `dotnet-aspnetcore`, `dotnet-blazor`, `dotnet-maui`, `dotnet-winforms` ni `dotnet-data`: no aplican.

## Invariantes — violarlas es un bug, no una preferencia

1. **Cero reflection** en `Abstractions`, `Core`, `FileSystem` y `Operations`. Todo por source generator:
   bindings compilados de Avalonia, CommunityToolkit.Mvvm, DI de tiempo de compilación (Jab o Pure.DI),
   `JsonSerializerContext`, `LibraryImport` para P/Invoke.
   Esos cuatro proyectos llevan `IsAotCompatible=true`: si un analizador se queja, el código está mal, no el analizador.
2. **`x:CompileBindings="True"` en toda vista.** Un `ReflectionBinding` es un error de revisión.
3. **Excepciones solo para bugs.** Todo resultado esperado de I/O (bloqueado, denegado, conflicto, no encontrado)
   viaja en una union de `Abstractions`. Un `catch` que traga una excepción de I/O para devolver `false` se rechaza.
4. **Nada de LINQ ni asignaciones por ítem** en rutas calientes: enumeración, orden, filtro, cálculo de columnas.
   Usar `FileSystemEnumerator<T>`, structs, spans, `ArrayPool`.
5. **`App` no referencia ningún adaptador concreto.** Todo entra por DI contra `IFileSystemProvider`.
   Solo `Host` (raíz de composición) referencia adaptadores; los módulos se registran por `ITekiumModule`.
6. **El contrato de plugins vive en un solo ensamblado compartido** entre host y plugin. Nunca duplicarlo:
   dos copias del mismo tipo producen `InvalidCastException` en el ALC.
7. **Sin `InvariantGlobalization`.** La ordenación de nombres depende de la cultura.
8. **Ningún literal visible al usuario en código o XAML.** Todo texto sale del catálogo, por su clave generada.
   Única excepción aceptada: el nombre de producto `TekiumCommander` (título de ventana y nombre de la aplicación en la barra de menús de macOS), que es marca.
   `en` es la fuente de verdad; al agregar una clave se actualiza `lang/en.po` en el mismo commit.
   La clave es el `msgctxt`; el generador crea el miembro en `Strings` (ADR 0010). El guarda de XAML lo verifica.
9. **Toda cantidad va por pluralización CLDR**, nunca `if (n == 1)` ni `string.Format` a mano. Hay idiomas con 3, 4 y 6 formas plurales.
10. **Layouts neutros en dirección.** Prohibido `HorizontalAlignment="Left"`/`"Right"` y márgenes asimétricos hardcodeados:
    va `FlowDirection` y márgenes lógicos, para que RTL no obligue a rehacer vistas.
11. **No se traducen** atajos de teclado, rutas, esquemas del VFS, claves de configuración ni logs.
12. `TreatWarningsAsErrors` está activo a propósito. No se silencia un warning sin un comentario que explique por qué.
13. **Runtime-async siempre activo** (`Features=runtime-async=on` en `Directory.Build.props`). No se desactiva por proyecto
    ni se escriben máquinas de estado o awaiters a mano. Ver `docs/adr/0003`.
14. **Unions de C# 15 para todo valor "uno de N"**, con la sintaxis `union X(A, B, ...)` y casos como tipos propios.
    Nunca rama `_` en un `switch` sobre una union. Ver `docs/adr/0004`.

## Comandos

```bash
dotnet build                                            # debe quedar limpio, warnings = errores
dotnet test                                             # suite completa
dotnet test tests/Tekium.Commander.Core.Tests           # núcleo puro, rápido
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks             # todos, con presupuestos
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only List100k   # uno solo, aislado
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only TypeAheadMiss100k   # una tecla de búsqueda al teclear, sin coincidencia (ADR 0026)
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only Copy1GB    # copia de 1 GB contra cp (deja 1 GB en el temporal)
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only Search    # Alt+F7 contra find y grep (genera 200 000 archivos en el temporal la primera vez; ADR 0059)
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only Compare1GB  # comparar por contenido contra cmp, informativo (deja 2 GB en el temporal; ADR 0062)
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only SftpWan --rtt 50 --phase links   # SFTP en enlace lento contra sftp; necesita Docker, informativo (ADR 0023 §4)
dotnet run -c Release --project tests/Tekium.Commander.Benchmarks -- --only SftpWan --rtt 50 --phase small --width 8   # fuerza cuántos archivos a la vez (ADR 0024)
TEKIUM_SNAPSHOT_DIR=<dir> dotnet test tests/Tekium.Commander.App.Tests      # además guarda capturas PNG de la ventana
dotnet run --project src/Tekium.Commander.Host [ruta]   # la app; Host es el ejecutable
dotnet publish src/Tekium.Commander.Host -c Release     # R2R composite, NO AOT
packaging/macos/build.sh [arm64|x64]                    # .app firmado ad hoc, .zip y .pkg con Velopack (ADR 0034, 0049)
TEKIUM_MAC_SIGN_APP="Developer ID Application: …" TEKIUM_MAC_SIGN_INSTALL="Developer ID Installer: …" TEKIUM_MAC_NOTARY=TekiumCommander packaging/macos/build.sh   # con Developer ID, notarizado y grapado (ADR 0066)
packaging/macos/universal.sh                            # tras build.sh arm64 y x64: un .pkg que instala la de cada Mac (ADR 0049)
git tag v$(packaging/version.sh) && git push origin v$(packaging/version.sh)   # GitHub genera todos los paquetes y publica el Release (ADR 0049)
packaging/downloads.sh                                  # descargas por Release: apps, actualizaciones (delta/full) y búsquedas, sin las del workflow
packaging/windows/build.sh [x64|arm64]                  # Setup.exe + portable con Velopack, desde cualquier SO (ADR 0030)
packaging/linux/build.sh [x64|arm64]                    # AppImage con Velopack, en un contenedor Docker (ADR 0031)
packaging/linux/verify.sh [x64|arm64]                   # revisa su contenido; lo ejecuta con X virtual si Docker corre esa arquitectura
packaging/linux/update-test.sh <versión vieja> [close|restart]   # una copia instalada se actualiza sola en un contenedor (ADR 0032)
packaging/linux/update-failures.sh <versión> [arm64]   # feed ausente, rechazado, corrupto y AppImage de solo lectura: la app sigue viva
TEKIUM_VERSION=0.5.1 packaging/linux/build.sh arm64     # empaqueta otra versión sin tocar el csproj; TEKIUM_FEED_URL=https://… fija el feed
packaging/icons/render.sh                               # tras cambiar un SVG de assets/icons: regenera los PNG (solo macOS)
TEKIUM_EXIT_AFTER_FIRST_RENDER=1 <publish>/TekiumCommander <ruta>   # mide arranque y navegación → frame
TEKIUM_TRACE_ARCHIVE=<zip> TEKIUM_EXIT_AFTER_FIRST_RENDER=1 <publish>/TekiumCommander <carpeta>   # + carga de plugins y Enter sobre el zip
```

Los benchmarks tienen presupuestos (ver `PLAN.md` §4) y fallan el build si se exceden. No subirlos para que pase: investigar la regresión.
En macOS el listado depende de si los archivos del directorio tienen vnodes vivos (~92 ms recién creado o tocado, ~230 ms
en primera visita; ADR 0011). Reportar siempre en qué estado se midió: recién creado es el mejor caso, no la referencia.
Para medir la primera visita: `find /System /Library /usr /Applications -xdev >/dev/null` antes de la corrida.

## Flujo de trabajo esperado

- **TDD en `Core`**: test primero, siempre. Es código puro y determinista.
- **`FileSystem`**: no TDD. Filesystem en memoria para la lógica, integración real para el comportamiento del SO.
- Cada decisión de arquitectura nueva va a `docs/adr/NNNN-titulo.md` y se resume en la tabla de `PLAN.md` §1.
- Antes de agregar una dependencia: ¿tiene source generators o usa reflection en runtime? Si es lo segundo, buscar otra.

## Estilo

- `readonly record struct` para datos de alta frecuencia (`FileEntry`), `sealed class` por defecto para el resto.
- `internal` por defecto; público solo lo que el contrato de plugins expone.
- Nombres y comentarios en inglés en el código; documentación del repositorio en español.
- Los catálogos de idioma viven en `lang/<cultura>.po`. Agregar un idioma no debe requerir recompilar ni tocar código.
- Un archivo por tipo. Nada de clases `Helper` o `Utils`.

## Fuera de alcance

Editor de texto, terminal integrada, sincronización de carpetas: después de M6, como plugins, no en el núcleo.
Los visores se adelantaron por pedido del usuario (ADR 0035): cada formato es un plugin que entrega un modelo y la app lo dibuja.

**Búsqueda indexada: no implementar hasta M7.** `IFileIndex` existe como puerto desde el inicio y nada más.
Hasta M7 la búsqueda es recorrido directo (Alt+F7, ADR 0059). Cuando llegue M7, el motor se elige midiendo contra SQLite FTS5, no por
preferencia. **Nunca cachear listados de directorio en disco**: el kernel ya los cachea y una caché desactualizada en un
gestor de archivos es un bug de corrección, no un trade-off de rendimiento.
