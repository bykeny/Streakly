resource "azurerm_postgresql_flexible_server" "streakly" {
  name                          = var.postgres_server_name
  resource_group_name           = azurerm_resource_group.streakly.name
  location                      = azurerm_resource_group.streakly.location
  version                       = "16"
  administrator_login           = var.postgres_admin_username
  administrator_password        = var.postgres_admin_password
  sku_name                      = "B_Standard_B1ms"
  storage_mb                    = 32768
  backup_retention_days         = 7
  public_network_access_enabled = true
}

resource "azurerm_postgresql_flexible_server_database" "streakly" {
  name      = "streakly"
  server_id = azurerm_postgresql_flexible_server.streakly.id
  collation = "en_US.utf8"
  charset   = "UTF8"
}

resource "azurerm_postgresql_flexible_server_configuration" "pgvector" {
  name      = "azure.extensions"
  server_id = azurerm_postgresql_flexible_server.streakly.id
  value     = "VECTOR"
}

resource "azurerm_postgresql_flexible_server_firewall_rule" "allow_azure_services" {
  name             = "allow-azure-services"
  server_id        = azurerm_postgresql_flexible_server.streakly.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}
