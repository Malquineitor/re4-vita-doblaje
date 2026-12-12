# Doblaje en español de Resident Evil 4 para PS Vita

Herramienta portable de Windows para aplicar el doblaje de la campaña principal al port de **Catchuru Preto, versión 1.0.2** (`RE4GC0001`). Incluye los diálogos de juego, las llamadas de radio, las cinemáticas en tiempo real y cinco cinemáticas en video del paquete local. *Separate Ways* requiere su propio doblaje.

## Descarga

**[Abrir todas las descargas de la última versión en GitHub](https://github.com/Malquineitor/re4-vita-doblaje/releases/latest)**

Con el port 1.0.2 ya instalado en la Vita, descarga **dos archivos** de esa página.

1. **Voces y cinemáticas** (`RE4-Vita-Doblaje.zip`, 274 MB en GitHub). Deja el ZIP comprimido.
2. **Un instalador portable para Windows** (41–45 MB). Elige x64 para la mayoría de los PC, x86 para Windows de 32 bits o ARM64 para Windows en ARM.

## Instalación

1. Extrae el ZIP del instalador y abre `RE4-Vita-Doblaje.exe` en Windows. El programa se ejecuta directamente, sin asistente de instalación.
2. Cierra el juego en la consola. Abre VitaShell, selecciona el modo USB y conecta el almacenamiento donde está instalado el port. Puedes elegir la unidad o la carpeta del juego con **Elegir carpeta**.
3. Carga `RE4-Vita-Doblaje.zip`, el paquete de voces. Pulsa **Instalar** y espera a que termine la verificación. El programa guarda un respaldo en el PC antes de modificar la Vita.
4. Expulsa la unidad desde Windows. Abre el juego con el idioma **Español**. Comprueba que puedas saltar la introducción, entrar a la primera casa y escuchar a Leon en castellano.

Para volver al estado anterior, conecta la misma Vita, selecciona **Restaurar** y elige la carpeta de respaldo que creó el instalador.

## Compatibilidad y archivos

- El instalador comprueba el identificador, el ejecutable, la tabla de `data.pak`, el índice de comprobación y los archivos afectados antes de aplicar el parche.
- El paquete de voces recoge 229 pistas de eventos y radio, voces de salas y personajes y cinco videos. El port, las imágenes de disco y el doblaje son materiales externos al código de este repositorio. El instalador de Windows requiere el paquete de voces compatible.
- La corrección del cierre consiste en escribir las voces de salas y personajes en `data.pak` con el índice actualizado. Así el port utiliza su carga nativa durante la transición después de la introducción.

## Compatibilidad con Windows

Los portables incluyen .NET 10 y están compilados para x64, x86 y ARM64. Microsoft admite versiones vigentes de Windows 11 y determinadas ediciones LTSC o Enterprise de Windows 10. El historial de pruebas está en la pestaña **Actions**. [Windows compatibles con .NET 10](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions).

Los ejecutables se distribuyen sin firma digital. SmartScreen puede advertir sobre una descarga nueva y Smart App Control o una política de empresa puede bloquearla. Las sumas SHA-256 de la página de descarga permiten comprobar la integridad de los archivos. [SmartScreen y la reputación de aplicaciones](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).

## Compilar

Instala el SDK de .NET 10 en Windows y ejecuta `powershell -ExecutionPolicy Bypass -File .\compilar.ps1` desde la raíz. El resultado es un ejecutable portable x64 en `artifacts/portable`. Usa `-Arquitectura x86` o `-Arquitectura arm64` para las otras variantes.

## Créditos

- **Capcom**, juego original.
- **Catchuru Preto**, port de PS Vita. [Repositorio activo del autor](https://git.confessoque.com/Catchuru/RE4-PSVITA-PORT).
- **EstudioCases**, su reparto y su equipo técnico, doblaje al castellano para GameCube. Gracias por el trabajo de doblaje. [Página oficial del doblaje](https://www.estudiocases.com/post/resident-evil-4-gamecube-wii-doblaje-castellano-subtitulos).

[Informe de la transición tras la intro](docs/informe-cierre.md).
