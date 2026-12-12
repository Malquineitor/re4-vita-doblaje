# Cierre al saltar la introducción en el port 1.0.2

Con una primera adaptación del doblaje en archivos sueltos, saltar la introducción podía cerrar el port `RE4GC0001` con el error `C2-12828-1`. El volcado de la Vita señala la inicialización de la primera sala `r100`, que intentó leer una textura mientras seguían activos datos de la sala anterior `r120`.

El instalador integra las voces de salas y personajes dentro de las entradas existentes de `data.pak`. Conserva su tamaño y geometría y actualiza las sumas por entrada en `data.pak.sum`. Los bancos de eventos, la radio y los videos se cargan desde la ruta de audio del idioma español.

Con la corrección aplicada manualmente, se pudo saltar la introducción y continuar en una PS Vita. La adaptación de las voces conserva el ejecutable del port. Se trata de una corrección de la instalación del doblaje y queda documentada para quien mantenga el port o prepare otra adaptación de audio.

[Registro de incidencias del port](https://git.confessoque.com/Catchuru/RE4-PSVITA-PORT/issues).
