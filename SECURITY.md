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
| Nombres de equipo (opción 12, DNS inverso) | Inyección en la UI, logs o CSV | Se reducen a letras, números, `-`, `_` y `.` con largo máximo; otros textos externos pierden caracteres de control e invisibles (bidi, ancho cero). El CSV neutraliza celdas que empiezan con `=`, `+`, `-` o `@`. |
| Cambios de IP con `netsh` | Inyección de argumentos | Las IP se validan con un parser estricto (solo cuatro octetos decimales) y se re-serializan antes de usarlas; los argumentos se pasan sin shell; `netsh.exe` y `mstsc.exe` se ejecutan con ruta absoluta de System32. |
| Carpeta `%ProgramData%\IpDash` | Un usuario sin privilegios planta archivos o links que la app (elevada) lee o sobrescribe | La carpeta se crea con dueño Administradores y permisos de escritura solo para Administradores y SYSTEM. Si ya existía con otro dueño o era un link, se aparta y se crea una nueva. Las escrituras son atómicas (archivo temporal + reemplazo). |
| Librerías nativas del `.exe` único | El `.exe` descomprime librerías de WPF al iniciar; por defecto en `%TEMP%`, donde un programa sin privilegios podría plantar una DLL que IpDash (elevada) cargaría | Antes de cargar WPF, IpDash se reinicia una vez para descomprimirlas en `%ProgramData%\IpDash\runtime`, con dueño Administradores y escritura solo para administradores. Si esa carpeta no es confiable, se aparta; si no se puede proteger, la app no inicia. Las llamadas nativas propias solo cargan DLL de System32. El paquete MSIX no descomprime nada. |
| Firewall de Windows | Exponer el puerto 67 | La regla solo permite UDP 67 y solo para el ejecutable de IpDash. El servidor escucha únicamente en la IP del adaptador elegido. |
| Descarga de la lista de fabricantes | Archivo malicioso o enorme | Solo HTTPS al sitio del IEEE (las redirecciones también tienen que quedarse en `ieee.org` por HTTPS, sin cookies), solo cuando el usuario la pide, con límite de tamaño, y se procesa como texto. |
| Respuestas DNS (pestaña Diagnóstico) | Mensajes manipulados, bucles de compresión | Cliente propio con lectura acotada: punteros solo hacia atrás y con tope, longitudes verificadas, ID y origen de la respuesta comprobados; probado con 20.000 respuestas aleatorias. |
| Entradas de diagnóstico | Abuso como herramienta de ataque | Destino validado (IP o nombre DNS), como máximo 1024 puertos y 1000 pings por ejecución, sin ejecutar comandos del sistema. |
| Dependencias | Paquetes con vulnerabilidades | NuGet audit hace fallar el build ante vulnerabilidades conocidas; Dependabot propone actualizaciones; CodeQL analiza el código en cada cambio. |
| Proceso de IpDash | Carga de DLL desde lugares no confiables | Política de mitigación de Windows: no se cargan DLL desde recursos de red ni archivos marcados de integridad baja, y las DLL de Windows se toman primero de System32. |
| Actualización desde la app | Un ejecutable falso o alterado se instala con permisos de administrador | Solo cuando el usuario lo pide. Solo HTTPS a `github.com`/`api.github.com`/`*.githubusercontent.com` (también las redirecciones), límites de tamaño, el SHA-256 debe coincidir con el `SHA256SUMS.txt` de la release y GitHub debe tener una atestación de procedencia de este repositorio para ese hash exacto. Se vuelve a comprobar el hash justo antes de reemplazar el `.exe`. Si algo falla, no se instala nada. |
| Cadena de compilación | Una acción de GitHub comprometida altera el ejecutable | Todas las acciones están fijadas por hash de commit (Dependabot las actualiza), permisos mínimos por job, checkout sin credenciales persistidas, procedencia firmada de cada archivo publicado. OpenSSF Scorecard evalúa estas prácticas cada semana. |

Fuera de alcance: DHCP no tiene autenticación, así que cualquier equipo de la red puede pedir direcciones o
agotar el rango. Eso es una limitación del protocolo, no de IpDash. Usalo en redes que controlás.

## Verificar un ejecutable

Cada build de GitHub Actions publica `SHA256SUMS.txt`, el SBOM `IpDash.spdx.json` (lista de todas las librerías incluidas) y una atestación de procedencia firmada:

```powershell
gh attestation verify IpDash.exe --repo piogaretto/ipdash
```

Si la verificación pasa, el archivo salió de este repositorio y de su workflow, sin modificaciones.
