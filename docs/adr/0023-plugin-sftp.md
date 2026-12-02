# 0023 — Plugin SFTP

**Estado:** en curso · 2026-12-02 · M5

## Contexto

ADR 0021 eligió SSH.NET y fijó claves de host y credenciales. ADR 0022 dio al contrato rutas con servidor,
`Unavailable`, preguntas al usuario y cierre del módulo. Este ADR registra el plugin, por pasos:

1. empaquetado;
2. proveedor y sesiones;
3. claves de host y autenticación;
4. diálogos y aceptación.

**M5 no está cumplido hasta el paso 4.**

## 1. Empaquetado

- **`plugins/Tekium.Commander.Plugin.Sftp`**, con `SSH.NET` por CPM. Es el primer plugin con dependencias propias:
  `Renci.SshNet.dll` y `BouncyCastle.Cryptography.dll` viajan en su carpeta, sin copia del contrato.
- **`IsAotCompatible`** también aquí, aunque no es uno de los cuatro proyectos sin reflection: las dos bibliotecas no
  dan advertencias de recorte (ADR 0021), así que el analizador vigila nuestro código.
- **`Register` no toca tipos de SSH.NET.** Solo registra `sftp` como esquema remoto con puerto 22, y la biblioteca no
  se carga hasta la primera conexión.
- **Prueba con el `PluginHost` real** desde la carpeta del plugin:
  - antes de usarla, SSH.NET no está cargada;
  - al pedirla, se resuelve en el contexto del plugin y desde su carpeta, nunca en el contexto por defecto;
  - al descargar, el contexto se recolecta y el esquema remoto desaparece.
- **Arranque** (publicación Release, carpeta personal, alternando con y sin el plugin):
  - el primer frame no cambia (308–330 ms en los dos casos);
  - cargar los plugins, después del primer frame, sigue en unos 10 ms.
