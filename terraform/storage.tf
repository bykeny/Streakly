resource "azurerm_storage_account" "avatars" {
  name                     = var.storage_account_name
  resource_group_name      = azurerm_resource_group.streakly.name
  location                 = azurerm_resource_group.streakly.location
  account_tier             = "Standard"
  account_replication_type = "LRS"
  min_tls_version          = "TLS1_2"
}

resource "azurerm_storage_container" "avatars" {
  name                  = "avatars"
  storage_account_id    = azurerm_storage_account.avatars.id
  container_access_type = "private"
}
