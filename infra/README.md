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

## Despliegue académico (15/12/2026, autorizado por Coordinación)

1. **Fase 1 (Infraestructura, Uli):** `az deployment group what-if` y luego `create` con `deployApp=false` y `image=''`. Crea identidad, Key Vault, Log Analytics, Application Insights y el entorno.
2. **Secretos (Uli):** cargar en Key Vault `jwt-signing-key` (Base64, 32+ bytes), `mongodb-connection-string` e `idempotency-key-secret`. Nunca en el repositorio.
3. **OIDC (Uli):** credencial federada para `repo:rutitasrutitas-eng/Rutitas_BackEnd:environment:produccion`, con rol sobre el grupo de recursos que permita crear asignaciones de rol; variables del repositorio `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_RESOURCE_GROUP`, `AZURE_ACR_NAME` y `ALERT_EMAIL`; environment `produccion` con revisor obligatorio.
4. **Fase 2 (Backend, Mark):** push a `deploy/academico` → `cd.yml` (build en ACR, imagen por digest, `what-if`, despliegue y `/health/ready`).
5. **Limpieza:** `az group delete` del grupo de recursos al terminar la evaluación, o escalar a 0 réplicas.
