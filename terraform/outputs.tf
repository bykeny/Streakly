output "container_app_url" {
  description = "Public FQDN of the Streakly Container App"
  value       = azurerm_container_app.streakly.latest_revision_fqdn
}

output "postgres_fqdn" {
  description = "FQDN of the PostgreSQL Flexible Server with pgvector"
  value       = azurerm_postgresql_flexible_server.streakly.fqdn
}

output "key_vault_uri" {
  description = "URI of the Azure Key Vault"
  value       = azurerm_key_vault.streakly.vault_uri
}

output "app_insights_id" {
  description = "Application Insights App ID"
  value       = azurerm_application_insights.streakly.app_id
}
