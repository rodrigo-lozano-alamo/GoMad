# Publicación en Google Play y App Store

## Ya preparado en el código

- [x] Identificador definitivo de la app: **`es.gomad.app`** (`MiPrimerProyecto.csproj`). Se puede cambiar
      **hasta la primera publicación**; después ya no (sería otra app). Si preferís otro, cambiadlo ya.
- [x] La compilación Release de Android genera el **`.aab`** que exige Google Play. La firma se pasa desde fuera:
      nunca se guarda en el repositorio (`.gitignore` excluye `*.keystore`, `*.jks`, `*.p12`, `*.pfx`, `*.key`).
- [x] La compilación Release de iOS archiva para la App Store (`ArchiveOnBuild`, `ios-arm64`).
- [x] URL del servidor separada para pruebas (Debug) y para la app publicada (Release): `AppConfig.cs`.
- [x] Manifiesto de privacidad de Apple completo (`PrivacyInfo.xcprivacy`): faltaba declarar `UserDefaults`,
      que la app usa para guardar los datos de la persona. Sin eso, App Store Connect rechaza el envío.
- [x] `ITSAppUsesNonExemptEncryption = false` en `Info.plist`: solo se usa HTTPS, así que Apple no pide la
      documentación de exportación en cada envío.
- [x] Textos de permisos en español (micrófono y reconocimiento de voz) en `Info.plist`.
- [x] Voluntarios en la app: inicio de sesión con usuario, contraseña y municipio, igual que en la web.
      Antes usaba un código antiguo que el servidor ya no aceptaba.

## Pendiente antes del primer envío

### Cuentas (empezad pronto: tardan)
- [ ] **Google Play Console**: pago único de 25 $. Si la cuenta es **personal**, Google exige una prueba cerrada
      con al menos 12 personas durante 14 días antes de poder publicar. Con una cuenta de **organización**
      (asociación) no hace falta, pero piden el número **D-U-N-S**, que es gratis y tarda de días a semanas.
      Comprobad las condiciones vigentes al abrir la cuenta.
- [ ] **Apple Developer Program**: 99 $/año. Como organización también hace falta el D-U-N-S.
- [ ] **Un Mac** (propio, prestado o alquilado en la nube) para compilar y subir la versión de iOS.

### Datos que faltan en el código
- [ ] `HelpPhoneNumber` real en `AppConfig.cs` y `helpPhoneNumber` en `GoMad.Server/wwwroot/app.js`.
- [ ] `ProductionApiUrl` en `AppConfig.cs`: la URL HTTPS del servidor en la nube (ver [NUBE.md](NUBE.md)).
- [ ] Decidir si la app es **solo para iPhone** o también para iPad. Hoy `Info.plist` incluye iPad
      (`UIDeviceFamily` 1 y 2), lo que obliga a hacer capturas de iPad y a que Apple la revise en iPad.
      Si solo es para iPhone, dejad únicamente `<integer>1</integer>`.

### Firma de Android (una sola vez)
```powershell
keytool -genkeypair -v -keystore gomad.keystore -alias gomad -keyalg RSA -keysize 2048 -validity 10000
```
- Guardad `gomad.keystore` y su contraseña **fuera del repositorio** y con copia de seguridad (un gestor de
  contraseñas de la asociación). Si se pierde, no se puede actualizar la app.
- Activad **Play App Signing** al subir la primera versión: Google guarda la clave definitiva y la vuestra queda
  como clave de subida, que se puede reponer si se pierde.

### Compilar las versiones de tienda
```powershell
# Android (.aab en MiPrimerProyecto/bin/Release/net10.0-android/publish)
$env:GOMAD_KEY_PASS = "..."   # no lo escribáis en ningún fichero
dotnet publish MiPrimerProyecto -f net10.0-android -c Release `
  -p:AndroidSigningKeyStore=C:\ruta\gomad.keystore -p:AndroidSigningKeyAlias=gomad `
  -p:AndroidSigningKeyPass=env:GOMAD_KEY_PASS -p:AndroidSigningStorePass=env:GOMAD_KEY_PASS `
  -p:ApplicationVersion=1 -p:ApplicationDisplayVersion=1.0

# iOS (en el Mac)
dotnet publish MiPrimerProyecto -f net10.0-ios -c Release -p:IncludeApple=true `
  -p:CodesignKey="Apple Distribution: ..." -p:CodesignProvision="GoMad App Store"
```
`ApplicationVersion` tiene que **subir en cada envío** (1, 2, 3…), aunque la versión visible siga siendo la misma.

### Privacidad (obligatorio en las dos tiendas)
- [ ] **Política de privacidad publicada en una URL** (las dos tiendas la piden). Tiene que explicar quién es
      el responsable, qué datos se recogen (nombre, teléfono, dirección, texto de los pedidos, que puede incluir
      medicinas), para qué, cuánto tiempo se guardan, quién los ve (voluntarios del municipio), los encargados
      del tratamiento (Google Cloud si se usa Firestore; Anthropic si se activa Claude) y cómo ejercer los
      derechos. Conviene que la revise alguien que sepa de protección de datos.
- [ ] **Google Play → Seguridad de los datos** y **App Store → Privacidad de la app**. Datos que se recogen:
      nombre, teléfono, dirección postal, contenido generado por el usuario (el pedido) y posiblemente
      información de salud (medicinas). Se usan solo para el funcionamiento de la app, no se comparten con
      fines publicitarios, no hay rastreo y van cifrados (HTTPS).
      El audio **no** lo recoge GoMad: lo transcribe el sistema del teléfono.
- [ ] **Borrar mis datos**: Google Play exige poder pedir que se borren los datos. Hay que añadir una opción
      en «Mis datos» que borre el perfil y el historial del teléfono, y una forma (correo o formulario)
      de pedir que se borren del servidor.

### Ficha de la tienda
- [ ] Icono 512×512 (Play) / 1024×1024 (Apple), sin transparencia. Partid de `imagenes/`.
- [ ] Gráfico de cabecera 1024×500 (solo Play).
- [ ] Capturas: al menos 2 de móvil (Play) y las del tamaño de iPhone más grande que pida App Store Connect
      (y de iPad si se mantiene).
- [ ] Cuestionario de clasificación de contenido (Play) y de edad (Apple): sin contenido sensible.
- [ ] **Cuenta de prueba para la revisión de Apple** (y Google): un voluntario y un municipio de prueba en el
      servidor de producción, con las instrucciones en las notas para el revisor. Sin eso, rechazan la app
      porque no pueden ver la parte de voluntarios.

Propuesta de textos:

> **Nombre:** GoMad – Tu compra a casa
>
> **Descripción corta (80 caracteres):** Pide la compra o las medicinas hablando y un voluntario te las lleva a casa.
>
> **Descripción:** GoMad ayuda a las personas mayores o con movilidad reducida a recibir en casa la compra y las
> medicinas. Solo hay que tocar un botón y decir lo que necesitas: GoMad lo escribe, te lo lee en voz alta para
> que compruebes que está bien y lo envía a los voluntarios de tu municipio. Letra grande, botones grandes,
> avisos por voz y un botón para llamar si necesitas ayuda. Los voluntarios ven los pedidos de su zona, cómo
> llegar y pueden llamar antes de ir.

## Siguientes mejoras recomendadas (no bloquean la publicación)
- Pruebas automáticas: interpretación por reglas (`RuleBasedOrderInterpreter.Interpret` es estático y fácil de
  probar) y endpoints con `WebApplicationFactory`.
- Notificaciones push a los voluntarios cuando entra un pedido (Firebase Cloud Messaging).
- Estado «Lo llevo yo» para que dos voluntarios no vayan al mismo pedido.
