<p align="center">
  <img src="Assets/Square150x150Logo.png" alt="Icono de YBackup" width="112">
</p>

<h1 align="center">YBackup</h1>

<p align="center">Copias de seguridad de archivos, carpetas y bases de datos en Windows.</p>

<p align="center">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white">
  <img alt="WinUI 3" src="https://img.shields.io/badge/UI-WinUI%203-0078D4?logo=windows&amp;logoColor=white">
</p>

<p align="center"><a href="#funciones">Funciones</a> · <a href="#primeros-pasos">Primeros pasos</a> · <a href="#nube-y-correo">Nube y correo</a> · <a href="#compilar">Compilar</a></p>

## Funciones

| Área | Qué puedes hacer |
| --- | --- |
| **Archivos y carpetas** | Añadir varios orígenes, elegir si se incluyen subcarpetas y guardar en ZIP o en el contenedor sin compresión `.backup`. El ZIP admite varios niveles de compresión y cifrado AES-256 con contraseña para las copias completas de archivos. |
| **Bases de datos** | Seleccionar y respaldar varias bases de SQL Server y MySQL o MariaDB. SQL Server genera copias nativas `.bak`. MySQL y MariaDB se respaldan mediante un volcado SQL. |
| **Tipos de copia y retención** | Crear copias completas, diferenciales e incrementales de archivos y carpetas. Configurar cuántas copias conservar, incluidas las dependencias necesarias para restaurar las copias retenidas. |
| **Destinos** | Guardar en disco local, OneDrive o Google Drive. Elegir un destino principal y destinos adicionales. Identificar un disco local mediante un archivo en la raíz o por su nombre de volumen. |
| **Restauración** | Abrir una copia local o descargarla desde la nube. Recuperar archivos seleccionados o restaurar una base de datos. |
| **Tareas** | Crear, editar, duplicar, pausar, importar y exportar tareas. Ejecutarlas ahora o programarlas por día, semana o mes. Ver las ejecuciones en curso, detenerlas y consultar su historial. |
| **Avisos y correo** | Ver en Resumen las tareas activas que llevan al menos siete días sin una copia correcta. Enviar por correo el resultado de cada tarea que tenga activado el resumen. |
| **Registro de actividad** | Filtrar por fecha, hora y errores, cambiar el orden y exportar a texto. Consultar el detalle de una ejecución en bloques de 250 entradas y copiar el registro completo al portapapeles desde «Más información». |
| **Interfaz y ayuda** | Elegir tema, color de énfasis, zoom e idioma. Consultar la ayuda general y las guías de configuración, y guardar la ayuda general como PDF o imprimirla. |

YBackup está disponible en español, catalán, inglés, francés, italiano y portugués.

## Primeros pasos

1. En **Destinos**, configura la carpeta local o autoriza la cuenta de nube que quieras usar.
2. Pulsa **Nueva copia** para hacer una copia manual, o **Nueva tarea** para guardar una configuración reutilizable. Ambas opciones están en **Resumen**.
3. Añade los archivos, carpetas o bases de datos, elige el destino y ajusta el formato de la copia.
4. Consulta **Registro de actividad** o abre **Historial** en la fila de la tarea para ver el resultado. En **Restaurar** puedes comprobar la copia recuperando archivos en una carpeta de prueba.

### Tareas programadas

Cada tarea tiene su propia programación, orígenes, destinos y retención. Puedes ejecutar scripts PowerShell, CMD o BAT antes y después de la copia, con sus argumentos.

Para ejecutar una tarea con la sesión cerrada, prográmala desde la cuenta de Windows que la utilizará. El Programador de tareas de Windows conserva la credencial y ejecuta `YBackup.TaskRunner.exe` en segundo plano. La cuenta necesita acceso a los orígenes, los destinos y los recursos de red. YBackup comprueba el acceso de la sesión a los destinos locales y avisa si detecta un problema. Las tareas importadas quedan desactivadas y sus contraseñas y cadenas de conexión se vuelven a introducir en el equipo de destino.

### Copias y restauración

- Las **diferenciales** comparan los archivos con la copia completa base. Si se han eliminado archivos desde esa base, YBackup pide crear una nueva copia completa.
- Las **incrementales** comparan con el respaldo anterior y registran las eliminaciones. La restauración necesita la copia completa y los incrementos de la cadena.
- Las diferenciales e incrementales se aplican a archivos y carpetas y usan ZIP sin cifrado AES. Las bases de datos se respaldan como copias completas.
- Si un archivo o carpeta no puede leerse, la copia continúa con los demás. El resultado indica los elementos omitidos y sus errores; las tareas los incluyen en el historial y en el correo de finalización. En una copia con omisiones se pospone la retención para conservar copias anteriores completas.
- Conserva la contraseña de cada ZIP cifrado. YBackup protege las contraseñas de ZIP guardadas en tareas mediante DPAPI, en el perfil de Windows que las configuró.
- Restaurar una base de datos puede reemplazar la base elegida. Para SQL Server remoto, usa una ruta UNC compartida y concede acceso a la cuenta del servicio SQL Server. Si el destino es la nube, configura la carpeta temporal UNC en **Ajustes**.

## Nube y correo

### OneDrive y Google Drive

En **Destinos**, introduce el Client ID de tu aplicación de escritorio y pulsa **Autorizar cuenta**. Para Google Drive, habilita **Drive API** en el proyecto de Google Cloud e introduce también el secreto del cliente. El navegador solicita el consentimiento y YBackup transfiere las copias mediante la API del proveedor.

La carpeta se configura con una ruta relativa a la raíz del almacenamiento. Por ejemplo, `Backups/YBackup/Equipo`. Si dejas el campo vacío, YBackup utiliza `YBackup`. Cada perfil de Windows autoriza sus propias cuentas. Puedes abrir la guía del proveedor desde el botón **?** de su tarjeta.

### Correo de notificación

En **Ajustes → Cuenta de correo**, puedes conectar Gmail o Microsoft mediante OAuth y autorizar el envío en el navegador. Configura primero **OAuth de correo**. Puedes introducir un registro propio o copiar el registro de un destino compatible. El correo guarda una copia independiente de esa configuración y solicita su propio permiso de envío. Habilita **Gmail API** para Gmail o añade el permiso delegado **Mail.Send** de Microsoft Graph para Microsoft.

También puedes configurar SMTP con STARTTLS o SSL/TLS y la contraseña que pida el proveedor. Usa **Enviar prueba** para comprobar la cuenta y activa el resumen por correo en las tareas que lo necesiten. Desde **Registro de actividad** también puedes exportar el registro a texto y enviarlo como adjunto mediante el cuadro SMTP de exportación.

YBackup protege los secretos OAuth y las credenciales guardadas mediante DPAPI para el perfil de Windows que los configuró.

## Requisitos

- Windows 10 versión 1809 (build 17763) o posterior, o Windows 11.
- Para compilar, SDK de .NET 10 y Visual Studio con las herramientas de desarrollo de aplicaciones de Windows y WinUI 3.
- Acceso a los servidores y permisos de copia o restauración para las bases de datos que uses. La distribución x64 incluye los clientes MySQL. Para exportaciones, puedes seleccionar otro `mysqldump.exe` o `mariadb-dump.exe` en **Ajustes → Bases de datos**; si la ruta no existe, YBackup usa el cliente incluido.

## Compilar

Abre [YBackup.slnx](YBackup.slnx) en Visual Studio o ejecuta desde PowerShell, en la raíz del proyecto:

```powershell
.\Build.ps1 -Configuration Release -Platform x64
```

La compilación deja `YBackup.exe`, `YBackup.TaskRunner.exe` y sus dependencias en `artifacts/x64/Release/`. Conserva juntos los archivos de esa carpeta. El script también acepta `-Platform ARM64`.

El script localiza las herramientas de generación de recursos PRI en Visual Studio. Si MSBuild indica que faltan `Microsoft.Build.AppxPackage` o `Microsoft.Build.Packaging.Pri`, revisa el componente de desarrollo de aplicaciones de Windows de Visual Studio.

## Código y tecnologías

- `Views/` y `MainWindow.xaml` contienen la interfaz en WinUI 3.
- `Services/` implementa las copias, destinos, correo y programación.
- `YBackup.TaskRunner/` contiene el ejecutor de tareas en segundo plano.
- El proyecto usa C# y .NET 10, Windows App SDK, SharpZipLib, Microsoft.Data.SqlClient y MySqlConnector.

## Licencia

El proyecto aún no tiene una licencia general de distribución. Las herramientas de terceros conservan sus licencias.
