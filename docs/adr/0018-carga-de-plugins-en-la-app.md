# 0018 — Carga de plugins en la app: después del primer frame, desde `plugins/`

**Estado:** aceptada · 2026-12-02 · M4, paso 5

## Contexto

El host de plugins (ADR 0015) y el proveedor ZIP (ADR 0017) estaban probados por separado; la app real no cargaba
ningún plugin. El arranque en frío tiene presupuesto (< 400 ms hasta panel usable, PLAN §4) y ningún plugin puede
pagarlo: un plugin lento, roto o incompatible no debe retrasar el primer frame ni impedir que la app abra.

## Decisión

- **Los plugins viven en `plugins/<carpeta>/` junto al ejecutable**, en compilación y en publicación. `Host` los lista
  como `TekiumPlugin` (proyecto y carpeta) y los referencia solo para el orden de compilación
  (`ReferenceOutputAssembly=false`): ni `Host` ni `App` ven sus tipos. El build copia su salida; la publicación copia
  esa misma salida sin `.xml` ni `runtimeconfig.dev.json`.
- **Se cargan después del primer frame**, cuando los dos paneles ya están listos: `PluginStartup` (en `App`, creado
  por la composición con `PluginHost` sobre el catálogo de la app) corre `LoadAll` en el pool. El catálogo es
  copy-on-write, así que los paneles siguen resolviendo proveedores mientras tanto. Antes de que entren, Enter sobre
  un `.zip` no hace nada, como sobre cualquier archivo.
- **Cada resultado va al log**, sin traducir (invariante 11); un plugin inválido, incompatible o que falla no detiene
  la app. Mostrar esos resultados en la interfaz queda para cuando haya un panel de plugins.
- **El plugin se publica en IL**, fuera del composite R2R (un contexto colectible no comparte la imagen composite).
  Publicar el plugin con su propio R2R exige restaurarlo para el RID de la publicación dentro del mismo build, y no se
  logró de forma limpia; con las medidas de abajo no hace falta. Si la primera entrada a un zip llega a pesar, se
  retoma con datos.
- Medición en la app real: `TEKIUM_TRACE_ARCHIVE=<archivo>` (con `TEKIUM_TRACE_STARTUP=1` o
  `TEKIUM_EXIT_AFTER_FIRST_RENDER=1`) mide la carga de plugins y Enter sobre ese archivo hasta el frame, dos veces:
  la primera con el código del plugin sin compilar y el índice por armar, la segunda con el índice en caché. Va por el
  mismo camino que la tecla (`OpenSelectedAsync`).

## Medidas

macOS, Apple Silicon, publicación R2R, cinco corridas. Zips recién creados (en la caché de páginas: el mejor caso).

| Escenario | Medido |
|---|---|
| Arranque hasta el primer frame, sin `plugins/` / con el plugin de archivos | 281–289 ms / 276–293 ms: sin cambio |
| Cargar los plugins (uno), después del primer frame | 9–17 ms |
| Enter sobre un zip de 1 000 entradas (deflate, 125 KB) → frame | primera 41–48 ms; de nuevo 13–15 ms |
| Enter sobre un zip de 100 000 entradas (9,8 MB) → frame | primera 115–123 ms; de nuevo 22–30 ms |

La diferencia entre la primera y la segunda entrada es compilar el código del plugin más armar el índice; las dos
caben con holgura en el presupuesto de navegación (< 200 ms hasta el primer render de 100 000 entradas).

## Consecuencias

- Prueba sobre la ventana real: el plugin de archivos se dispone en `plugins/archives/` junto a las pruebas, la ventana
  lo carga sola después de abrir (antes no hay formato registrado) y Enter abre un zip sin ningún módulo referenciado.
  Verificado en rojo quitando la carga de la ventana.
- Encontrado al medir: un `foreach` sobre un `ReadOnlySpan` que cruza un `await` compila con runtime-async y da
  `NullReferenceException` al reanudar. Se reemplazó por un bucle simple; no usar spans a través de `await`.
- Pendiente en M4: TAR, y la descarga tras uso real (un panel entró y salió, se copió algo).
