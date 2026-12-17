# Publicar IpDash en Microsoft Store

La Store firma el paquete con un certificado de Microsoft, así que quien instala IpDash desde ahí
no ve el aviso de SmartScreen. El CI ya genera el `.msix`; estos pasos se hacen una sola vez.

## 1. Cuenta de desarrollador (gratis para personas)

1. Entrá a <https://storedeveloper.microsoft.com> e iniciá sesión con tu cuenta Microsoft.
2. Elegí cuenta **individual**. Pide verificar identidad con un documento y una selfie.

## 2. Reservar el nombre y copiar la identidad

1. En [Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview) → **Apps y juegos** → **Nueva app** → nombre `IpDash` (o el que quede libre).
2. En **Administración del producto → Identidad del producto** copiá estos tres valores:
   - `Package/Identity/Name`
   - `Package/Identity/Publisher` (empieza con `CN=`)
   - `Package/Properties/PublisherDisplayName`
3. En GitHub: **Settings → Secrets and variables → Actions → Variables**, creá:
   - `STORE_IDENTITY_NAME`
   - `STORE_PUBLISHER`
   - `STORE_PUBLISHER_DISPLAY_NAME`

El próximo build genera un `.msix` con esa identidad (artifact `IpDash-msix`).

## 3. Primera presentación

1. **Precios y disponibilidad**: gratis, todos los mercados.
2. **Propiedades**: categoría *Herramientas para desarrolladores* o *Utilidades*. Privacidad: link a
   [PRIVACY.md](../PRIVACY.md).
3. **Paquetes**: subí el `.msix` del último build.
4. **Funcionalidades restringidas**: el paquete declara `runFullTrust` y `allowElevation`. Justificación sugerida:
   > IpDash cambia la configuración IPv4 de los adaptadores (netsh) y ejecuta un servidor DHCP en el puerto UDP 67.
   > Ambas operaciones requieren privilegios de administrador en Windows.
5. **Listado de la Store** (español e inglés): descripción, al menos una captura de pantalla (1366×768 o mayor).
6. Enviar. La certificación suele tardar de unas horas a 3 días hábiles.

## Actualizaciones

Cada build incrementa la versión (`0.1.<número de run>.0`). Para publicar una versión nueva, creá una
presentación nueva en Partner Center y subí el `.msix` más reciente.

## Probar el MSIX localmente

```powershell
./build/package-msix.ps1 -SignWithDevCert
```

Firma con un certificado de prueba. Para instalarlo hay que agregar ese certificado a *Personas de confianza*.
