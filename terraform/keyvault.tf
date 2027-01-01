data "azurerm_client_config" "current" {}

resource "azurerm_user_assigned_identity" "streakly" {
  name                = "id-streakly"
  resource_group_name = azurerm_resource_group.streakly.name
  location            = azurerm_resource_group.streakly.location
}

resource "azurerm_key_vault" "streakly" {
  name                        = var.key_vault_name
  resource_group_name         = azurerm_resource_group.streakly.name
  location                    = azurerm_resource_group.streakly.location
  tenant_id                   = data.azurerm_client_config.current.tenant_id
  sku_name                    = "standard"
  rbac_authorization_enabled  = true
  purge_protection_enabled    = false
  soft_delete_retention_days  = 7
}

resource "azurerm_role_assignment" "app_kv_secrets_user" {
  scope                = azurerm_key_vault.streakly.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.streakly.principal_id
}

resource "azurerm_key_vault_secret" "database_url" {
  name         = "database-url"
  value        = "Host=${azurerm_postgresql_flexible_server.streakly.fqdn};Port=5432;Database=streakly;Username=${var.postgres_admin_username};Password=${var.postgres_admin_password};SSL Mode=Require;Trust Server Certificate=true"
  key_vault_id = azurerm_key_vault.streakly.id
}

resource "azurerm_key_vault_secret" "smtp_username" {
  name         = "smtp-username"
  value        = var.smtp_username
  key_vault_id = azurerm_key_vault.streakly.id
}

resource "azurerm_key_vault_secret" "smtp_password" {
  name         = "smtp-password"
  value        = var.smtp_password
  key_vault_id = azurerm_key_vault.streakly.id
}

resource "azurerm_key_vault_secret" "ai_openai_api_key" {
  name         = "ai-openai-api-key"
  value        = var.ai_openai_api_key != "" ? var.ai_openai_api_key : "not-configured"
  key_vault_id = azurerm_key_vault.streakly.id
}
