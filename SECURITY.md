# Seguridad

## Reportar una vulnerabilidad

**No abras un issue público.** Usá el reporte privado de GitHub:
[Security → Report a vulnerability](https://github.com/piogaretto/ipdash/security/advisories/new).

Incluí la versión, los pasos para reproducirlo y el impacto. Vas a recibir una respuesta en un máximo de 7 días.
Una vez corregido se publica una versión nueva y un aviso (advisory) con el crédito correspondiente.

## Versiones con soporte

Solo la última versión publicada recibe correcciones de seguridad.

## Modelo de amenazas

IpDash corre como administrador porque Windows lo exige para cambiar la IP de un adaptador y para usar el
puerto UDP 67. Eso la vuelve un objetivo interesante, así que el diseño parte de estas reglas:

| Superficie | Riesgo | Mitigación |
|---|---|---|
| Paquetes DHCP de la red | Datos manipulados, inundación | Parser con límites estrictos y probado con datos aleatorios; se descartan MAC de broadcast/multicast, paquetes de puertos que no son 67/68 y de relays (salvo que se habilite); límite de paquetes por segundo global y por cliente; el lease se guarda como mucho cada 2 s. |
| Nombres de equipo (opción 12, DNS inverso) | Inyección en la UI, logs o CSV | Se reducen a letras, números, `-`, `_` y `.` con largo máximo. El CSV neutraliza celdas que empiezan con `=`, `+`, `-` o `@`. |
| Cambios de IP con `netsh` | Inyección de argumentos | Las IP se validan con un parser estricto (solo cuatro octetos decimales) y se re-serializan antes de usarlas; los argumentos se pasan sin shell; `netsh.exe` y `mstsc.exe` se ejecutan con ruta absoluta de System32. |
| Carpeta `%ProgramData%\IpDash` | Un usuario sin privilegios planta archivos o links que la app (elevada) lee o sobrescribe | La carpeta se crea con dueño Administradores y permisos de escritura solo para Administradores y SYSTEM. Si ya existía con otro dueño o era un link, se aparta y se crea una nueva. Las escrituras son atómicas (archivo temporal + reemplazo). |
| Firewall de Windows | Exponer el puerto 67 | La regla solo permite UDP 67 y solo para el ejecutable de IpDash. El servidor escucha únicamente en la IP del adaptador elegido. |
| Descarga de la lista de fabricantes | Archivo malicioso o enorme | Solo HTTPS al sitio del IEEE, solo cuando el usuario la pide, con límite de tamaño, y se procesa como texto. |
| Respuestas DNS (pestaña Diagnóstico) | Mensajes manipulados, bucles de compresión | Cliente propio con lectura acotada: punteros solo hacia atrás y con tope, longitudes verificadas, ID y origen de la respuesta comprobados; probado con 20.000 respuestas aleatorias. |
| Entradas de diagnóstico | Abuso como herramienta de ataque | Destino validado (IP o nombre DNS), como máximo 1024 puertos y 1000 pings por ejecución, sin ejecutar comandos del sistema. |
| Dependencias | Paquetes con vulnerabilidades | NuGet audit hace fallar el build ante vulnerabilidades conocidas; Dependabot propone actualizaciones; CodeQL analiza el código en cada cambio. |

Fuera de alcance: DHCP no tiene autenticación, así que cualquier equipo de la red puede pedir direcciones o
agotar el rango. Eso es una limitación del protocolo, no de IpDash. Usalo en redes que controlás.

## Verificar un ejecutable

Cada build de GitHub Actions publica `SHA256SUMS.txt`, el SBOM `IpDash.spdx.json` (lista de todas las librerías incluidas) y una atestación de procedencia firmada:

```powershell
gh attestation verify IpDash.exe --repo piogaretto/ipdash
```

Si la verificación pasa, el archivo salió de este repositorio y de su workflow, sin modificaciones.
