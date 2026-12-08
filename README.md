<<<<<<< HEAD
# YBackup

Aplicación de escritorio para crear, programar y restaurar copias de seguridad desde Windows. YBackup reúne en una interfaz WinUI la protección de archivos y carpetas, la exportación de datos de SQL Server y MySQL, la gestión de destinos y el registro de actividad.

> Proyecto en desarrollo. Algunas integraciones —como la conexión directa con OneDrive o Google Drive— requieren configuración OAuth propia y todavía no se incluyen como flujo de autenticación integrado.
=======
<p align="center">
  <img src="YBackup/Assets/Square150x150Logo.png" alt="Icono de YBackup" width="112">
</p>

<h1 align="center">YBackup</h1>

<p align="center"><strong>Copias de seguridad para Windows, con control sobre cada tarea.</strong><br>
Protege archivos, carpetas y bases de datos; programa ejecuciones y restaura cuando lo necesites.</p>

<p align="center">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white">
  <img alt="WinUI 3" src="https://img.shields.io/badge/UI-WinUI%203-0078D4?logo=windows&logoColor=white">
  <img alt="Windows" src="https://img.shields.io/badge/Plataforma-Windows-0078D4?logo=windows&logoColor=white">
</p>

<p align="center"><a href="#funciones">Funciones</a> · <a href="#tecnologías">Tecnologías</a> · <a href="#requisitos">Requisitos</a> · <a href="#compilar">Compilar</a></p>

<p align="center"><a href="VERIFICATION.md">Registro de verificación</a></p>

---

YBackup es una aplicación de escritorio para crear, programar y restaurar copias de seguridad. Reúne en una interfaz WinUI la protección de archivos y carpetas, la exportación de datos de SQL Server y MySQL, la gestión de destinos y el registro de actividad.

> Proyecto en desarrollo. La integración directa con OneDrive y Google Drive usa OAuth; para activarla hacen falta aplicaciones registradas por el propietario y autorización de cada cuenta.
>>>>>>> 19f9977 (Versión Beta 1)

## Funciones

- **Archivos y carpetas:** crea copias comprimidas en ZIP o en el contenedor sin compresión de YBackup.
- **Compresión:** elige entre guardar sin comprimir, modo rápido, equilibrado o máximo.
- **Protección ZIP:** cifra las entradas con AES-256 mediante contraseña.
<<<<<<< HEAD
- **Bases de datos:** exporta datos de tablas de SQL Server y MySQL a sentencias SQL, que después se guardan en la copia.
- **Copias completas y diferenciales:** genera una copia completa y luego almacena los cambios detectados. La restauración diferencial requiere conservar la copia completa base.
- **Programación:** registra tareas periódicas en el Programador de tareas de Windows.
- **Scripts:** ejecuta scripts PowerShell, CMD o BAT antes y después de una tarea programada y registra sus resultados.
- **Retención:** configura cuántas copias conservar; se protege la copia completa necesaria para restaurar una diferencial retenida.
- **Destinos:** guarda en disco o en carpetas sincronizadas por los clientes oficiales de OneDrive o Google Drive.
- **Restauración:** explora los ficheros de un archivo, permite elegir elementos y recuperarlos en una carpeta.
- **Actividad:** conserva eventos y errores en un registro JSONL y permite exportarlos. La opción de correo abre un borrador para que adjuntes el archivo exportado.
=======
- **Bases de datos:** permite enumerar, respaldar y restaurar bases de SQL Server y MySQL. MySQL usa `mysqldump` y `mysql`; SQL Server genera un `.bak` en el destino y restaura sus archivos de datos con rutas reubicadas. La restauración pide confirmación porque reemplaza la base seleccionada.
- **Copias completas y diferenciales:** las tareas de archivos y carpetas pueden guardar una copia completa y luego solo los archivos modificados. YBackup valida el conjunto completo de archivos en el manifiesto y permite restaurar todos o seleccionar los actuales. La restauración diferencial necesita su copia completa base.
- **Tareas independientes:** crea varias tareas, cada una con uno o varios archivos/carpetas de origen y su propio destino, formato, retención y scripts. Los archivos seleccionados en grupo se añaden juntos; al guardar una copia con varios orígenes, YBackup conserva carpetas separadas dentro del archivo para evitar colisiones de nombres. Cada tarea puede ejecutarse manualmente o programarse en el Programador de tareas de Windows para ejecutarse aunque el usuario haya cerrado sesión o el equipo esté en la pantalla de inicio de sesión. Un ejecutable de consola separado procesa las tareas sin iniciar la interfaz WinUI. Cada usuario crea sus tareas desde su propia sesión; Windows almacena la contraseña necesaria y YBackup no la guarda. También se pueden editar, pausar o eliminar.
- **Scripts:** ejecuta scripts PowerShell, CMD o BAT antes y después de una tarea programada y registra sus resultados.
- **Retención:** configura cuántas copias conservar; se protege la copia completa necesaria para restaurar una diferencial retenida.
- **Destinos:** disco local, OneDrive y Google Drive mediante OAuth y sus APIs. En **Destinos** puedes indicar para cada proveedor una subcarpeta relativa dentro de `YBackup` (por ejemplo, `Backups/Mis copias`); todas las copias de ese proveedor usan esa ruta. Si se deja vacía, se usa `YBackup`. Listado, restauración y retención apuntan a la misma carpeta. Los tokens de actualización se cifran con DPAPI para el usuario de Windows actual.
- **Restauración:** explora un archivo local o lista y descarga una copia desde la nube; permite elegir elementos y recuperarlos en una carpeta. Las copias MySQL se importan en el motor elegido.
- **Actividad y correo:** conserva eventos y errores en un registro JSONL, permite exportarlo y enviarlo como adjunto mediante SMTP. Además, cada tarea puede enviar un resumen de éxito o fallo a varios destinatarios al terminar. La cuenta SMTP se configura en Ajustes y su contraseña se cifra con DPAPI para el usuario de Windows actual.
>>>>>>> 19f9977 (Versión Beta 1)
- **Interfaz:** navegación lateral contraíble y temas claro, oscuro y del sistema, con controles WinUI.

## Tecnologías

| Tecnología | Uso |
| --- | --- |
| C# y .NET 10 | Lenguaje y plataforma de la aplicación |
| WinUI 3 y Windows App SDK | Interfaz nativa de escritorio para Windows |
| CommunityToolkit.Mvvm | Herramientas de soporte para aplicaciones WinUI |
| Microsoft.Data.SqlClient | Acceso a SQL Server |
| MySqlConnector | Acceso a MySQL |
| SharpZipLib | ZIP con cifrado AES |
| Programador de tareas de Windows | Ejecución recurrente de copias |
<<<<<<< HEAD
=======
| YBackup.TaskRunner | Proceso de consola independiente para ejecutar tareas sin interfaz interactiva |
| SMTP de .NET | Envío STARTTLS de registros y resúmenes de tareas |
| DPAPI de Windows | Protección de contraseñas SMTP y conexiones de tareas |
| OAuth 2.0 + PKCE, Microsoft Graph y Google Drive API | Autorización de cuenta, subida, listado y descarga de copias |
>>>>>>> 19f9977 (Versión Beta 1)

## Requisitos

- Windows 10 versión 1809 (build 17763) o posterior.
- SDK de .NET 10.
- Visual Studio con las herramientas de desarrollo de aplicaciones de Windows y WinUI 3 para compilar y ejecutar desde el entorno de desarrollo.
- Acceso a los servidores y credenciales correspondientes si se van a respaldar bases de datos.
<<<<<<< HEAD
- Cliente de sincronización de OneDrive o Google Drive instalado si se desea usar una carpeta sincronizada como destino.

## Compilar

Abre `YBackup.slnx` en Visual Studio y compila el proyecto `YBackup`. También puedes compilar desde PowerShell con el SDK instalado:

```powershell
dotnet restore YBackup.slnx
dotnet build YBackup/YBackup.csproj -c Debug
```

La solución usa WinUI 3 y necesita las herramientas de empaquetado y generación de recursos de Windows del entorno de Visual Studio. Si MSBuild informa que faltan tareas `Microsoft.Build.AppxPackage` o `Microsoft.Build.Packaging.Pri`, instala o repara el componente de desarrollo de aplicaciones de Windows en Visual Studio.
=======
- YBackup incluye los clientes `mysqldump.exe` y `mysql.exe` de MySQL Community y sus bibliotecas TLS. No hace falta instalar un servidor local: los clientes se conectan a servidores remotos MySQL / MariaDB. También se aceptan clientes externos mediante `MYSQLDUMP_PATH` y `MYSQL_PATH`. La contraseña de conexión se comunica mediante `MYSQL_PWD` al proceso cliente y las conexiones guardadas de las tareas se cifran con DPAPI para el usuario de Windows actual.
- Para OneDrive/Google Drive: Client ID de una aplicación de escritorio propia; Google requiere habilitar Drive API y guardar el secreto de cliente que entrega Google.
- Servidor SMTP con STARTTLS y remitente autorizado si se desea enviar el registro por correo (puerto habitual 587). El proveedor puede exigir contraseña de aplicación o autenticación específica.

## Compilar

Abre `YBackup.slnx` en Visual Studio y compila el proyecto `YBackup`. Para compilar desde PowerShell en un equipo con Visual Studio instalado, usa el script incluido:

```powershell
.\Build.ps1
```

El script localiza las tareas de generación de recursos PRI en la instalación de Visual Studio y las pasa a MSBuild. Para una compilación de distribución ejecuta `.\Build.ps1 -Configuration Release`; se puede elegir `-Platform ARM64` si se dispone de ese entorno. WinUI 3 necesita las herramientas de desarrollo de aplicaciones de Windows de Visual Studio.

El script deja la aplicación, sus clientes de base de datos y `YBackup.TaskRunner.exe` juntos en `artifacts/x64/Release/` para que se puedan ejecutar las tareas sin interfaz. Conserva todo en esa misma carpeta y abre YBackup desde allí: las tareas registradas usan el `YBackup.TaskRunner.exe` compañero de la aplicación. El script no crea carpetas de compilación con sufijos.

## Configurar nube directa

En **Destinos**, pega el Client ID OAuth directamente en la tarjeta de OneDrive o Google Drive; en Google pega también el secreto del cliente de escritorio. Esta es la única pantalla para editar esas credenciales; se guardan al pulsar **Autorizar cuenta**. Google requiere habilitar Drive API. Cada tarjeta incluye un botón independiente con icono de ayuda y tooltip en la esquina superior derecha, que abre los pasos de registro del proveedor. YBackup cifra el secreto guardado localmente con DPAPI, aunque Google advierte que los clientes de escritorio no pueden mantenerlo confidencial. Las copias se guardan en la carpeta `YBackup` de OneDrive o en la carpeta de aplicación `YBackup` de Drive; no requieren clientes de sincronización. Consulta las guías de [registro de aplicación de escritorio de Microsoft](https://learn.microsoft.com/en-us/entra/identity-platform/scenario-desktop-app-registration) y [OAuth de Google para aplicaciones de escritorio](https://developers.google.com/identity/protocols/oauth2/native-app).

Por defecto, NuGet conserva su auditoría de vulnerabilidades. Si la red de tu equipo bloquea `api.nuget.org` y aparece `NU1900` durante la restauración, puedes compilar sin esa consulta puntual con `.\Build.ps1 -Configuration Release -SkipNuGetAudit`. Esto no cambia las versiones de paquetes; vuelve a compilar sin la opción cuando NuGet esté accesible para recuperar la auditoría.
>>>>>>> 19f9977 (Versión Beta 1)

## Consideraciones

- La contraseña de un ZIP cifrado no se guarda en la configuración; si se pierde, el contenido no se puede descifrar.
<<<<<<< HEAD
- El volcado de base de datos documentado exporta datos de tablas como `INSERT`. No representa una copia física completa con todos los objetos, permisos y propiedades del servidor.
- Las copias diferenciales actuales se aplican a archivos y carpetas; las bases de datos deben respaldarse como copias completas.
- Para usar almacenamiento en la nube, configura una ruta local sincronizada desde la página **Destinos**. El estado de sincronización depende de la aplicación oficial del proveedor.
- La programación se ejecuta mediante el Programador de tareas de Windows con la identidad y permisos configurados para esa tarea.
=======
- MySQL / MariaDB usa los clientes MySQL incluidos (`mysqldump` y `mysql`) o los clientes MariaDB disponibles en el equipo, con estructura, rutinas, eventos y triggers. El cliente de respaldo es independiente del servidor y puede conectarse a otro equipo; la compatibilidad de autenticación depende de la versión y configuración del servidor. Consulta los avisos de redistribución junto a los binarios incluidos.
- SQL Server necesita permisos `BACKUP DATABASE` y `RESTORE DATABASE`; la cuenta del servicio SQL Server debe poder escribir el destino de las copias y leer la carpeta temporal de restauración. Si el servidor es remoto, ambos equipos deben acceder a una ruta UNC compartida. La restauración reemplaza la base de destino y fuerza el cierre de conexiones activas; revisa el nombre antes de confirmar.
- Las copias diferenciales actuales se aplican a archivos y carpetas; las bases de datos deben respaldarse como copias completas.
- Las copias diferenciales requieren ZIP sin cifrado AES y no se crean si detectan archivos eliminados desde la copia completa base; en ese caso crea una nueva copia completa. Estas restricciones evitan producir una cadena que no pueda reconstruirse fielmente.
- Para usar almacenamiento cloud, conecta cada proveedor por OAuth en **Destinos**. Cada perfil de Windows debe autorizar su propia cuenta; las tareas se ejecutan como ese usuario.
- Para copias SQL Server dirigidas a la nube, configura una ruta temporal UNC en **Ajustes**. El servicio SQL Server necesita permiso de escritura y la cuenta de Windows de YBackup lectura y escritura.
- El envío por correo requiere conexión al servidor SMTP y sus credenciales. La contraseña SMTP guardada en Ajustes se cifra con DPAPI para la cuenta actual.
- La programación se ejecuta con la cuenta de Windows que creó la tarea. Al programarla o volver a activarla, se solicita la contraseña de esa cuenta; se entrega al Programador de tareas de Windows y YBackup no la conserva. Cada usuario debe crear y configurar sus tareas desde su propia sesión. Para acceder a carpetas de red o destinos remotos, la cuenta debe tener los permisos correspondientes.
- Para que las tareas se ejecuten tras cerrar sesión, el Programador de tareas almacena la credencial de Windows y ejecuta `YBackup.TaskRunner.exe` en segundo plano con esa cuenta. El acceso a la nube usa el token OAuth DPAPI de ese perfil y requiere conexión a Internet.
>>>>>>> 19f9977 (Versión Beta 1)
- Comprueba periódicamente tus copias restaurándolas en una ubicación de prueba.

## Estructura

```text
YBackup.slnx
<<<<<<< HEAD
YBackup/
├── Assets/       Icono y recursos gráficos
├── Models/       Modelos de solicitudes y actividad
├── Services/     Copias, restauración, bases de datos y programación
├── Views/        Vistas WinUI
├── App.xaml      Recursos y temas
└── MainWindow.xaml
=======
├── YBackup/
│   ├── Assets/       Icono y recursos gráficos
│   ├── Models/       Modelos de solicitudes y actividad
│   ├── Services/     Copias, restauración, bases de datos y programación
│   ├── Views/        Vistas WinUI
│   ├── App.xaml      Recursos y temas
│   └── MainWindow.xaml
└── YBackup.TaskRunner/  Ejecutor de tareas sin interfaz gráfica
>>>>>>> 19f9977 (Versión Beta 1)
```

## Licencia

No se ha definido una licencia de distribución para este proyecto todavía.
<<<<<<< HEAD
****
=======

>>>>>>> 19f9977 (Versión Beta 1)
