# 0003 — Runtime-async activado en toda la solución

**Estado:** aceptada · 2026-12-01

## Contexto
.NET 11 introduce *runtime-async*: los métodos `async` se emiten como métodos marcados `MethodImplOptions.Async` y es el
runtime quien suspende y reanuda, sin la máquina de estados que genera el compilador. Menos asignaciones por `await`,
stacks de excepción limpios y mejor código bajo PGO. Para una app que hace I/O asíncrona en cada listado y en cada copia,
es rendimiento gratis.

Verificado en el SDK 11.0.100: **no viene activado por defecto**. Sin la bandera, el compilador sigue generando la máquina
de estados (tipos anidados `<Work>d__N`); con ella, el método queda marcado `Async` y sin tipos anidados.

## Decisión
`Directory.Build.props` activa `<Features>$(Features);runtime-async=on</Features>` para **todos** los proyectos, desde M0.
No hay código heredado que migrar: todo el código async de este repo nace con runtime-async.

## Consecuencias
- Verificado: un binario publicado autocontenido con R2R composite y runtime-async ejecuta correctamente y el método
  conserva la marca `Async` en runtime.
- **Medido en M1** (listado de 100 000 entradas, BenchmarkDotNet): con runtime-async 95,0 ms / 2,55 KB; sin él
  93,8 ms / 2,56 KB. **Sin diferencia medible**: el listado hace un solo `await` y el costo está en las syscalls. El
  beneficio esperado está en rutas con muchos `await` encadenados (la copia, M3); se mide de nuevo ahí.
- Regla de trabajo: no escribir `IAsyncStateMachine`, awaiters personalizados ni cadenas de `ContinueWith`; se espera
  que anulen la ventaja, a confirmar con la misma medición.
- Si un SDK futuro lo activa por defecto, la propiedad queda redundante pero inocua; se retira en ese momento con un ADR.
