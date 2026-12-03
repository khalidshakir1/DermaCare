# Deploying DermaCare Cloud Server on Oracle VM (`derma.devstackx.com`)

1. Publish the server on your build machine (for Ubuntu/Oracle Linux x64 or ARM64):
   ```bash
   dotnet publish src/DermaCare.CloudServer/DermaCare.CloudServer.csproj -c Release -r linux-x64 --self-contained true -o ./publish/cloud-server
   ```
   *(Use `-r linux-arm64` if your Oracle Ampere VM is ARM64.)*

2. Copy `./publish/cloud-server` to `/opt/dermacare-cloud` on your Oracle VM and run:
   ```bash
   chmod +x /opt/dermacare-cloud/DermaCare.CloudServer
   /opt/dermacare-cloud/DermaCare.CloudServer
   ```

3. Configure Nginx (`nginx-derma.conf`) and enable HTTPS with Certbot:
   ```bash
   sudo cp nginx-derma.conf /etc/nginx/sites-available/derma.devstackx.com
   sudo ln -s /etc/nginx/sites-available/derma.devstackx.com /etc/nginx/sites-enabled/
   sudo nginx -t && sudo systemctl reload nginx
   sudo certbot --nginx -d derma.devstackx.com
   ```

4. Access URLs:
   - **DevStackX Admin Console**: `https://derma.devstackx.com/admin` (default login: `devstackx` / `DevStackX@0318` — update in `appsettings.json`)
   - **Clinic Owner iOS & Android PWA**: `https://derma.devstackx.com/` (Open in Safari on iOS → Share → Add to Home Screen, or Chrome on Android → Install App)
