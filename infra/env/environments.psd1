# Where each environment lives. Everything else about it is in <environment>.bicepparam.
# test and prod don't exist yet: confirm the names (and create the groups) before the first deploy.
@{
    dev  = @{ ResourceGroup = 'rg-samsync-orbit-dev-eu' }
    test = @{ ResourceGroup = 'rg-samsync-orbit-test-eu' }
    prod = @{ ResourceGroup = 'rg-samsync-orbit-prod-eu' }
}
