# 0048 — Enter abre un archivo con la aplicación del sistema

**Estado:** aceptada · 2026-12-04 · M6

## Contexto

Enter y el doble clic solo entraban en carpetas y en archivos comprimidos. Sobre cualquier otro archivo no pasaba nada,
y sin ningún aviso. El usuario lo reportó probando el paquete: un `.pkg` no se abría.

## Decisión

- **Un archivo del disco local que no es un archivo comprimido se entrega a la aplicación que el sistema tiene asociada**
  al pulsar Enter o al hacer doble clic, como en Total Commander o en el Finder.
- Se usa el lanzador de Avalonia (`ILauncher.LaunchFileInfoAsync`):
  - en macOS va por `NSWorkspace`;
  - en Windows, por `ShellExecute`;
  - en Linux, por `xdg-open`.
  - No hay reflection ni código propio por sistema.
- **Un archivo comprimido sigue abriéndose como carpeta.** Se decide por el nombre, con la misma regla que ya existía
  (ADR 0016). Para abrir un zip con otra aplicación se usará «Abrir con», que todavía no existe.
- **Un archivo dentro de un comprimido o en un servidor no se entrega todavía**: el sistema no lo alcanza por ruta.
  Abrirlo exigiría extraerlo a un temporal y decidir cuándo borrarlo, y eso necesita su propio ADR.
- **Si el sistema no puede abrirlo**, porque no hay una aplicación asociada o porque la que había falló al arrancar, se
  dice en un informe con la ruta (`refuse.open_failed`).
- **Mientras cargan los plugins, al arrancar, no se entrega ningún archivo** (`AppPlugins.Loaded`). Hasta que el
  plugin de archivos comprimidos registra sus formatos, el nombre de un `.zip` no dice que es un comprimido, y Enter lo
  habría abierto en la Utilidad de Archivo. Durante esa fracción de segundo Enter no hace nada sobre un archivo, como
  dice el ADR 0018.
- El doble clic pasa por la ventana, igual que Enter (`FilePanel.OpenRequested`). Así hay una sola regla para los dos.

## Pruebas

En la ventana (Avalonia headless), con un lanzador sustituido:

- Enter y el doble clic sobre `plain.txt` lo entregan con su ruta del disco, y el panel no se mueve.
- Si el sistema no puede abrirlo, se informa.
- Un archivo dentro de un zip no se entrega.
- Enter sobre un zip o un tar sigue entrando en él.
