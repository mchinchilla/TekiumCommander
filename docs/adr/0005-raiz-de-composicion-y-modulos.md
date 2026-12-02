# 0005 — Raíz de composición en `Host` y módulos con el mismo contrato que los plugins

**Estado:** aceptada · 2026-12-01 · resuelve la decisión abierta de M0

## Contexto
La invariante 5 prohíbe que `App` referencie adaptadores concretos, pero un contenedor de DI de tiempo de compilación
necesita ver los tipos concretos en algún ensamblado. Además, el host de plugins (M4) no existía y nada ejercitaba el
camino por el que un plugin registra lo que aporta.

## Decisión
- **`Tekium.Commander.Host`** es el ejecutable (`AssemblyName=TekiumCommander`) y el **único** proyecto que referencia
  adaptadores (`FileSystem`, y en el futuro ninguno más: los plugins entran por ALC). Contiene `Program`, la
  configuración de publicación (R2R composite, autocontenido) y el contenedor.
- `App` pasa a ser biblioteca: vistas, view models y temas.
- **DI con Jab 0.12** (source generator, sin reflection). Su código generado compila limpio con `latest-all` y
  warnings como errores. Pure.DI no se evaluó: Jab cubrió el caso sin fricción.
- **`ITekiumModule`** en `Abstractions`: un módulo tiene `Id` y `Register(IModuleRegistry)`. El proveedor local es un
  módulo más (`LocalFileSystemModule`), cargado estáticamente por `Host` a través del mismo `ModuleCatalog` (Core) que
  usarán los plugins. Así el camino de los plugins se ejercita desde M1 sin pagar un ALC en el arranque.
- Registrar un esquema ya tomado es un resultado esperado (`RegistrationResult = Registered | SchemeTaken`); gana el
  primero.
- `internal` por defecto: `Core`, `FileSystem` y `App` abren sus internos solo al Host (`TekiumCommander`) y a sus tests
  con `InternalsVisibleTo`.

## Consecuencias
- Test de arquitectura: solo `Host` referencia adaptadores (comprobado que falla ante una referencia prohibida).
- El previewer de Avalonia arranca desde `Host` (`Program.BuildAvaloniaApp()`).
- En M4 el host de ALC descubre plugins y los pasa al mismo `ModuleCatalog`.
