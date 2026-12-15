# Infraestructura como código (Bicep)

`main.bicep` describe el Backend en **Azure Container Apps** con:

- **Identidad administrada** (sin contraseñas): lee secretos de **Key Vault** (rol *Secrets User*) y descarga la imagen del **ACR** (rol *AcrPull*).
- **Key Vault** con RBAC, *soft delete* y *purge protection*; auditoría enviada a Log Analytics.
- **HTTPS obligatorio** en el ingress (`allowInsecure: false`) y **1–3 réplicas** con escalado por concurrencia (balanceo del ingress administrado).
- **Observabilidad:** Log Analytics + Application Insights (sin claves locales), sondas `/health/live` y `/health/ready`, y alerta por errores 5xx.

**Estado:** definida, compilada y escaneada; **no desplegada** en la evaluación académica (presupuesto de $0 y sin despliegue autorizado). El despliegue se hace con `.github/workflows/cd.yml` (OIDC, aprobación manual, `what-if` y verificación de salud).

Validación local:

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null && echo BICEP_OK
docker run --rm -v "$PWD/infra:/infra" aquasec/trivy config /infra
```
