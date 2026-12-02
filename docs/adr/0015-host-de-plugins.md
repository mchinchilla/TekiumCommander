# 0015 — Host de plugins: contextos colectibles, manifiesto y descarga

**Estado:** aceptada · 2026-12-02 · primer paso de M4

## Contexto

M4 se cumple cuando se puede entrar a un `.zip` como si fuera carpeta y **descargar el plugin sin fugas**. La fuga
típica de un `AssemblyLoadContext` es una referencia olvidada: un proveedor registrado, un panel dentro de una ruta del
plugin, un tipo del contrato cargado dos veces. Antes de escribir el plugin de archivos comprimidos hacía falta un host
que cargue, rechace y descargue plugins, y una prueba de fugas que lo demuestre.

## Decisión

- **Un plugin es una carpeta** bajo `plugins/` junto al ejecutable, con `tekium-plugin.json` y su ensamblado:
  `id`, `assembly` (solo un nombre de archivo, nunca una ruta fuera de su carpeta), `module` (el tipo que implementa
  `ITekiumModule`). El manifiesto se lee con `System.Text.Json` generado por source generator, **antes** de cargar
  código.
- **La versión de contrato no se escribe a mano.** `Abstractions` lleva `AssemblyVersion` = `Major.Minor` de
  `ContractVersion` (una prueba los mantiene iguales), así que la referencia que el compilador dejó en el ensamblado del
  plugin dice contra qué compiló. El host la lee como metadatos (`System.Reflection.Metadata`), sin ejecutar nada: un
  plugin incompatible se rechaza sin correr, y un número en el manifiesto no puede desviarse del real.
- **Compatibilidad** (completa ADR 0007): mismo `Major` siempre. Mientras `Major` sea 0 cualquier `Minor` puede romper, así
  que se exige el `Minor` exacto; desde 1.0, un `Minor` menor o igual al del host. Regla pura en
  `Core.Modules.ContractCompatibility`, con pruebas.
- **Un `AssemblyLoadContext` colectible por plugin.** Sus dependencias se resuelven con `AssemblyDependencyResolver`
  desde su carpeta; `Tekium.Commander.Abstractions` siempre viene del contexto por defecto (invariante 6). El plugin
  referencia el contrato con `Private="false"` y `ExcludeAssets="runtime"`, y una prueba verifica que su carpeta no trae
  copia.
- **Todo resultado es una union** (`PluginLoadResult`: cargado, incompatible, inválido, falló; `PluginUnloadResult`:
  descargando, no cargado). El código del plugin (crear su módulo y registrarse) corre dentro de un `catch` general:
  lo que lance es un bug del plugin, se informa como `PluginFailed` y el host sigue. Es la única excepción a la
  invariante 3 y está en la frontera, no en el núcleo.
- **El id del módulo debe coincidir con el del manifiesto**, y no puede repetirse entre los cargados ni con un módulo
  interno.
- **Descargar** quita del catálogo todo lo que el módulo registró (`ModuleCatalog.Unload`) y descarga el contexto. Quien
  llama debe soltar antes lo que el plugin le dio (paneles, operaciones, manejadores); el resultado trae una
  `WeakReference` al contexto, y seguir viva tras recolectar es una fuga.
- **El catálogo es copy-on-write**: las búsquedas corren en cualquier hilo sin candado sobre una instantánea inmutable;
  cargar y descargar arman una nueva bajo un candado y la publican entera. Las operaciones resuelven proveedores en el
  pool mientras la UI carga o descarga plugins.
- Proyecto `Tekium.Commander.Plugins`: referencia solo `Abstractions` y `Core`, y queda fuera de los proyectos sin
  reflection (cargar un plugin es reflection por naturaleza).

## Consecuencias

- Prueba de fugas real: un plugin de prueba (`tests/plugins/Tekium.Commander.Plugin.Probe`) se compila como un plugin
  verdadero y se carga desde su carpeta, nunca referenciado; se usa por el catálogo, se descarga y se exige que su
  contexto se recolecte. Verificado que falla si el catálogo retiene el proveedor.
- Reglas de arquitectura nuevas: un plugin solo referencia el contrato; el host de plugins, el contrato y `Core`.
- Pendiente en M4: contrato 0.4 (rutas dentro de un archivo comprimido, lectura con acceso aleatorio, formatos que se
  abren con Enter), carga en la app después del primer frame, el plugin ZIP/TAR y la descarga tras uso real (un panel
  entró y salió, se copió algo).
