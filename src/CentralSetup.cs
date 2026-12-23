namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;

    // What the person already knows when the script is made. A value left empty becomes a parameter the script asks for.
    public sealed class CentralSetupOptions
    {
        public string StoreName = "PatchVice";
        public string AdminsGroup = "PatchVice Admins";
        public string OperatorsGroup = "PatchVice Operators";
        public string ReadersGroup = "PatchVice Readers";
        // Azure
        public string TenantId;
        public string SubscriptionId;
        public string ResourceGroup = "rg-patchvice";
        public string StorageAccount;
        public string Location = "westeurope";
        // The day the keys of the PCs stop working.
        public DateTime? SasEndDate;
        // File share: the folder on the file server, the share name and, if wanted, the OU for new groups.
        public string SharePath;
        public string ShareName = "PatchViceCentral";
        public string GroupPath;
    }

    // Makes the setup scripts. PatchVice never runs them: an administrator reads one and runs it once.
    // A value from the options is checked against the same pattern as the parameter before it is put into a script.
    public static class CentralSetup
    {
        public const string AppName = "PatchVice Central";

        const string GuidPattern = "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$";
        const string NamePattern = @"^[\p{L}\p{Nd} ._-]{1,64}$";
        // A share name may end with $ to hide it.
        const string SharePattern = @"^[A-Za-z0-9 ._-]{1,79}\$?$";
        const string PathPattern = @"^[A-Za-z]:\\[\p{L}\p{Nd} ._\\-]{1,200}$";
        const string UncPattern = @"^(\\\\[A-Za-z0-9._-]{1,253}\\[A-Za-z0-9 ._$-]{1,80})?$";
        const string OuPattern = @"^[\p{L}\p{Nd} ._=,-]{0,400}$";

        public static string AzureScript(CentralSetupOptions o)
        {
            o = o ?? new CentralSetupOptions();
            List<string> p = new List<string>();
            p.Add(Text("TenantId", o.TenantId, GuidPattern, true));
            p.Add(Text("SubscriptionId", o.SubscriptionId, GuidPattern, true));
            p.Add(Text("ResourceGroupName", o.ResourceGroup, @"^[A-Za-z0-9._()-]{1,90}$", true));
            p.Add(Text("StorageAccountName", o.StorageAccount, "^[a-z0-9]{3,24}$", true));
            p.Add(Text("Location", o.Location, "^[a-z0-9]{1,40}$", true));
            // 1.5 review: text in one fixed form. A [datetime] parameter reads 01-07-2027 the American way, whatever Windows is set to.
            p.Add("    # The day the keys of the PCs stop working, as year-month-day, for example 2027-06-30.\n" +
                Text("SasEndDate", o.SasEndDate.HasValue ? o.SasEndDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null, "^[0-9]{4}-[0-9]{2}-[0-9]{2}$", true));
            Common(p, o);
            return Build(Azure.Replace("@@APPNAME@@", AppName), p);
        }

        public static string ShareScript(CentralSetupOptions o)
        {
            o = o ?? new CentralSetupOptions();
            List<string> p = new List<string>();
            p.Add("    # The folder on this server, for example D:\\PatchViceCentral.\n" + Text("Path", o.SharePath, PathPattern, true));
            p.Add(Text("ShareName", o.ShareName, SharePattern, true));
            p.Add("    # Where new groups are made, as a distinguished name. Empty: the default container.\n" + Text("GroupPath", o.GroupPath, OuPattern, false));
            // 1.5 review: for a clustered file server or a DFS name, where the name of this computer is not the name the PCs use.
            p.Add("    # The address of the share as the PCs reach it, for example \\\\files.contoso.example\\PatchViceCentral. Empty: this server and the share name.\n" + Text("UncRoot", null, UncPattern, false));
            Common(p, o);
            return Build(Share, p);
        }

        static void Common(List<string> p, CentralSetupOptions o)
        {
            p.Add(Text("StoreName", o.StoreName, NamePattern, true));
            p.Add(Text("AdminsGroupName", o.AdminsGroup, NamePattern, true));
            p.Add(Text("OperatorsGroupName", o.OperatorsGroup, NamePattern, true));
            p.Add(Text("ReadersGroupName", o.ReadersGroup, NamePattern, true));
        }

        // One string parameter. The patterns allow no quote, so a value cannot end the literal it is put in.
        static string Text(string name, string value, string pattern, bool required)
        {
            bool has = !string.IsNullOrEmpty(value);
            if (has && (!Regex.IsMatch(value, pattern) || value.IndexOf('\n') >= 0))
                throw new ArgumentException("The value of " + name + " cannot be used in the script.");
            StringBuilder b = new StringBuilder();
            if (!has && required) b.Append("    [Parameter(Mandatory = $true)]\n");
            b.Append("    [ValidatePattern('").Append(pattern).Append("')]\n");
            b.Append("    [string]$").Append(name);
            if (has) b.Append(" = '").Append(value).Append('\'');
            else if (!required) b.Append(" = ''");
            return b.ToString();
        }

        // Windows line ends, whatever this file was saved with.
        static string Build(string template, List<string> parameters)
        {
            string s = template.Replace("@@PARAMS@@", string.Join(",\n\n", parameters.ToArray()));
            return s.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        const string Azure = @"#Requires -Version 5.1
#Requires -Modules Az.Accounts, Az.Storage, Az.Resources

<#
Sets up the central store of PatchVice in Azure. Read it before you run it.

It makes: a resource group, a storage account with the containers pv-status, pv-control and pv-config, three Entra
groups with their role assignments, the app registration ""PatchVice Central"", two stored access policies for the PCs
and the description of the store. What is already there is kept, so it can be run again, for example to move the end
date of the keys of the PCs.

You need: the right to create resources and role assignments in the subscription (Owner, or Contributor together with
User Access Administrator), the right to create groups and app registrations in Entra, and the module
Microsoft.Graph.Applications for the app registration.

Run it with -WhatIf first to see what would change. Every change is asked for, one question each, unless you add
-Confirm:$false. It signs in and chooses the tenant and subscription for this PowerShell window only (-Scope Process),
also with -WhatIf; the context saved for your other windows stays as it is.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
@@PARAMS@@
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# The keys end at 00:00 UTC of this day. It is read in one fixed form, so the language of Windows does not matter.
$end = [DateTime]::MinValue
if (-not [DateTime]::TryParseExact($SasEndDate, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$end)) {
    throw ""SasEndDate $SasEndDate is not a day. Write it as year-month-day, for example 2027-06-30.""
}
$end = [DateTime]::SpecifyKind($end, [DateTimeKind]::Utc)
if ($end -le [DateTime]::UtcNow) {
    throw ""SasEndDate $SasEndDate is not in the future. The keys of the PCs end at 00:00 UTC of that day, so give tomorrow or a later day.""
}

$appName = '@@APPNAME@@'
# The fixed application IDs of Azure Storage and Microsoft Graph.
$storageAppId = 'e406a681-f3d4-42a8-90b6-c2b029497af1'
$graphAppId = '00000003-0000-0000-c000-000000000000'

function Resolve-PatchViceGroup {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param([Parameter(Mandatory = $true)][string]$Name)

    $found = @(Get-AzADGroup -DisplayName $Name)
    # Two groups of one name: stop, so that rights never go to the wrong one.
    if ($found.Count -gt 1) { throw ""More than one group is named $Name. Give the script another group name."" }
    if ($found.Count -eq 1) { return $found[0] }
    if ($PSCmdlet.ShouldProcess($Name, 'Create Entra security group')) {
        $nickname = 'pv' + ($Name -replace '[^A-Za-z0-9]', '')
        return New-AzADGroup -DisplayName $Name -MailNickname $nickname -SecurityEnabled
    }
}

function Set-PatchViceRole {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)][string]$ObjectId,
        [Parameter(Mandatory = $true)][string]$RoleName,
        [Parameter(Mandatory = $true)][string]$Scope
    )

    # Only an assignment on this very container counts; an inherited one may go away without PatchVice knowing.
    $have = @(Get-AzRoleAssignment -ObjectId $ObjectId -Scope $Scope -ErrorAction SilentlyContinue |
        Where-Object { ($_.Scope -eq $Scope) -and ($_.RoleDefinitionName -eq $RoleName) })
    if ($have.Count -gt 0) { return }
    if ($PSCmdlet.ShouldProcess($Scope, ""Assign the role $RoleName to the group $ObjectId"")) {
        # A group that was just made is not known everywhere at once.
        for ($try = 1; $try -le 12; $try++) {
            try {
                New-AzRoleAssignment -ObjectId $ObjectId -RoleDefinitionName $RoleName -Scope $Scope | Out-Null
                return
            }
            catch {
                if ($_.Exception.Message -match 'already exists') { return }
                # Waiting does not help when the account may not assign roles.
                if ($_.Exception.Message -match 'AuthorizationFailed|does not have authorization|Forbidden') {
                    throw ""Your account may not assign roles on $Scope. That needs Owner or User Access Administrator. $($_.Exception.Message)""
                }
                if ($try -eq 12) { throw }
                Start-Sleep -Seconds 10
            }
        }
    }
}

function Set-PatchViceAccessPolicy {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)][string]$Container,
        [Parameter(Mandatory = $true)][string]$PolicyName,
        [Parameter(Mandatory = $true)][string]$Permission,
        [Parameter(Mandatory = $true)][datetime]$ExpiryTime,
        [Parameter(Mandatory = $true)]$Context
    )

    $existing = @(Get-AzStorageContainerStoredAccessPolicy -Container $Container -Context $Context |
        Where-Object { $_.Policy -eq $PolicyName })
    if ($existing.Count -eq 0) {
        if ($PSCmdlet.ShouldProcess($Container, ""Create the stored access policy $PolicyName"")) {
            New-AzStorageContainerStoredAccessPolicy -Container $Container -Policy $PolicyName -Permission $Permission -ExpiryTime $ExpiryTime -Context $Context | Out-Null
        }
        return
    }
    $sameEnd = ($null -ne $existing[0].ExpiryTime) -and (([DateTimeOffset]$existing[0].ExpiryTime).UtcDateTime -eq $ExpiryTime)
    $haveLetters = -join (([string]$existing[0].Permissions).ToCharArray() | Sort-Object)
    $wantLetters = -join ($Permission.ToCharArray() | Sort-Object)
    if ($sameEnd -and ($haveLetters -eq $wantLetters)) { return }
    if ($PSCmdlet.ShouldProcess($Container, ""Change the stored access policy $PolicyName"")) {
        Set-AzStorageContainerStoredAccessPolicy -Container $Container -Policy $PolicyName -Permission $Permission -ExpiryTime $ExpiryTime -Context $Context | Out-Null
    }
}

function Set-PatchViceBlob {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)][string]$Container,
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Text,
        [Parameter(Mandatory = $true)]$Context,
        [switch]$OnlyIfMissing
    )

    $existing = @(Get-AzStorageBlob -Container $Container -Context $Context | Where-Object { $_.Name -eq $Name })
    # Approvals, holds and settings that are there are the work of the administrators and are never replaced.
    if ($OnlyIfMissing -and ($existing.Count -gt 0)) { return }
    $temp = Join-Path -Path ([IO.Path]::GetTempPath()) -ChildPath ([IO.Path]::GetRandomFileName())
    try {
        if ($existing.Count -gt 0) {
            Get-AzStorageBlobContent -Container $Container -Blob $Name -Destination $temp -Context $Context -Force -WhatIf:$false -Confirm:$false | Out-Null
            if ([IO.File]::ReadAllText($temp) -ceq $Text) { return }
        }
        if ($PSCmdlet.ShouldProcess(""$Container/$Name"", 'Upload')) {
            [IO.File]::WriteAllText($temp, $Text)
            Set-AzStorageBlobContent -File $temp -Container $Container -Blob $Name -Context $Context -Force | Out-Null
        }
    }
    finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -WhatIf:$false -Confirm:$false }
    }
}

function Get-PatchViceScopeId {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)][string]$ResourceAppId,
        [Parameter(Mandatory = $true)][string]$ScopeName
    )

    $resource = @(Get-MgServicePrincipal -Filter ""appId eq '$ResourceAppId'"")
    if ($resource.Count -eq 0) {
        if ($PSCmdlet.ShouldProcess($ResourceAppId, 'Add the service principal to the tenant')) {
            $resource = @(New-MgServicePrincipal -AppId $ResourceAppId)
        }
    }
    if ($resource.Count -eq 0) { return }
    $scope = @($resource[0].Oauth2PermissionScopes | Where-Object { $_.Value -eq $ScopeName })
    if ($scope.Count -ne 1) { throw ""The permission $ScopeName was not found."" }
    return [string]$scope[0].Id
}

# Signing in changes nothing in Azure, so it also happens with -WhatIf. -Scope Process keeps the choice of tenant and
# subscription in this PowerShell window: the context that is saved for your other windows is not changed.
$context = Get-AzContext
if (($null -eq $context) -or ($context.Tenant.Id -ne $TenantId)) {
    Connect-AzAccount -Tenant $TenantId -Subscription $SubscriptionId -Scope Process -WhatIf:$false -Confirm:$false | Out-Null
}
Set-AzContext -Tenant $TenantId -Subscription $SubscriptionId -Scope Process -WhatIf:$false -Confirm:$false | Out-Null
Write-Output ""This PowerShell window now works in subscription $SubscriptionId. Your other windows are not changed.""

$adminGroup = Resolve-PatchViceGroup -Name $AdminsGroupName
$operatorGroup = Resolve-PatchViceGroup -Name $OperatorsGroupName
$readerGroup = Resolve-PatchViceGroup -Name $ReadersGroupName

# The app the administrators sign in with: a public client, so it has no secret.
Import-Module -Name Microsoft.Graph.Applications
Connect-MgGraph -TenantId $TenantId -Scopes 'Application.ReadWrite.All' | Out-Null
$app = $null
$apps = @(Get-MgApplication -Filter ""displayName eq '$appName'"")
if ($apps.Count -gt 1) { throw ""More than one app registration is named $appName. Remove the ones that are not used."" }
if ($apps.Count -eq 1) { $app = $apps[0] }

$storageScope = Get-PatchViceScopeId -ResourceAppId $storageAppId -ScopeName 'user_impersonation'
$userScope = Get-PatchViceScopeId -ResourceAppId $graphAppId -ScopeName 'User.Read'
if ($storageScope -and $userScope) {
    $required = @(
        @{ ResourceAppId = $storageAppId; ResourceAccess = @(@{ Id = $storageScope; Type = 'Scope' }) },
        @{ ResourceAppId = $graphAppId; ResourceAccess = @(@{ Id = $userScope; Type = 'Scope' }) }
    )
    if ($null -eq $app) {
        if ($PSCmdlet.ShouldProcess($appName, 'Create the app registration')) {
            $app = New-MgApplication -DisplayName $appName -SignInAudience 'AzureADMyOrg' -IsFallbackPublicClient -PublicClient @{ RedirectUris = @('http://localhost') } -RequiredResourceAccess $required
        }
    }
    else {
        $uris = @($app.PublicClient.RedirectUris | Where-Object { $_ })
        $granted = @($app.RequiredResourceAccess | ForEach-Object { $_.ResourceAccess } | ForEach-Object { [string]$_.Id })
        if (($uris -notcontains 'http://localhost') -or (-not $app.IsFallbackPublicClient) -or ($granted -notcontains $storageScope) -or ($granted -notcontains $userScope)) {
            if ($PSCmdlet.ShouldProcess($appName, 'Add the redirect address, public client flows and the two permissions that are missing')) {
                if ($uris -notcontains 'http://localhost') { $uris += 'http://localhost' }
                # The permissions the app already has stay; only the two that are missing are added.
                $merged = @()
                foreach ($entry in @($app.RequiredResourceAccess)) {
                    $access = @($entry.ResourceAccess | ForEach-Object { @{ Id = [string]$_.Id; Type = [string]$_.Type } })
                    $merged += @{ ResourceAppId = [string]$entry.ResourceAppId; ResourceAccess = $access }
                }
                foreach ($want in $required) {
                    $have = @($merged | Where-Object { $_.ResourceAppId -eq $want.ResourceAppId })
                    if ($have.Count -eq 0) { $merged += $want; continue }
                    $ids = @($have[0].ResourceAccess | ForEach-Object { $_.Id })
                    foreach ($one in $want.ResourceAccess) {
                        if ($ids -notcontains $one.Id) { $have[0].ResourceAccess = @($have[0].ResourceAccess) + $one }
                    }
                }
                Update-MgApplication -ApplicationId $app.Id -IsFallbackPublicClient -PublicClient @{ RedirectUris = $uris } -RequiredResourceAccess $merged
            }
        }
    }
}
$clientId = ''
if ($null -ne $app) {
    $clientId = [string]$app.AppId
    $principal = @(Get-MgServicePrincipal -Filter ""appId eq '$clientId'"")
    if (($principal.Count -eq 0) -and $PSCmdlet.ShouldProcess($appName, 'Add the app to the enterprise applications')) {
        New-MgServicePrincipal -AppId $clientId | Out-Null
    }
}

$resourceGroup = Get-AzResourceGroup -Name $ResourceGroupName -ErrorAction SilentlyContinue
if (($null -eq $resourceGroup) -and $PSCmdlet.ShouldProcess($ResourceGroupName, 'Create the resource group')) {
    New-AzResourceGroup -Name $ResourceGroupName -Location $Location | Out-Null
}

# Https only, no anonymous access, TLS 1.2 or newer.
$account = Get-AzStorageAccount -ResourceGroupName $ResourceGroupName -Name $StorageAccountName -ErrorAction SilentlyContinue
if ($null -eq $account) {
    if ($PSCmdlet.ShouldProcess($StorageAccountName, 'Create the storage account')) {
        $account = New-AzStorageAccount -ResourceGroupName $ResourceGroupName -Name $StorageAccountName -Location $Location -SkuName Standard_LRS -Kind StorageV2 -EnableHttpsTrafficOnly $true -AllowBlobPublicAccess $false -MinimumTlsVersion TLS1_2
    }
}
elseif ((-not $account.EnableHttpsTrafficOnly) -or ($account.AllowBlobPublicAccess -ne $false) -or ($account.MinimumTlsVersion -notin 'TLS1_2', 'TLS1_3')) {
    if ($PSCmdlet.ShouldProcess($StorageAccountName, 'Require https and TLS 1.2 and turn off public blob access')) {
        $account = Set-AzStorageAccount -ResourceGroupName $ResourceGroupName -Name $StorageAccountName -EnableHttpsTrafficOnly $true -AllowBlobPublicAccess $false -MinimumTlsVersion TLS1_2
    }
}
if ($null -eq $account) {
    Write-Output 'The storage account was not created, so the containers, roles and addresses are left out.'
    return
}
# The keys of the PCs are made with the account key. An account that refuses that key cannot give them.
if ($account.PSObject.Properties['AllowSharedKeyAccess'] -and ($account.AllowSharedKeyAccess -eq $false)) {
    throw ""Shared key access is turned off on the storage account $StorageAccountName (often by an Azure policy). The keys of the PCs need it. Turn on 'Allow storage account key access' for this account, or use a file share for the central store. Nothing more was changed.""
}

foreach ($name in 'pv-status', 'pv-control', 'pv-config') {
    $container = Get-AzRmStorageContainer -ResourceGroupName $ResourceGroupName -StorageAccountName $StorageAccountName -Name $name -ErrorAction SilentlyContinue
    if (($null -eq $container) -and $PSCmdlet.ShouldProcess($name, 'Create the container')) {
        New-AzRmStorageContainer -ResourceGroupName $ResourceGroupName -StorageAccountName $StorageAccountName -Name $name | Out-Null
    }
}

if (($null -eq $adminGroup) -or ($null -eq $operatorGroup) -or ($null -eq $readerGroup)) {
    Write-Output 'Not all groups were created, so the roles and the addresses are left out.'
    return
}

$reader = 'Storage Blob Data Reader'
$writer = 'Storage Blob Data Contributor'
$roles = @(
    @{ Container = 'pv-status'; Readers = $reader; Operators = $reader; Admins = $writer },
    @{ Container = 'pv-control'; Readers = $reader; Operators = $writer; Admins = $writer },
    @{ Container = 'pv-config'; Readers = $reader; Operators = $reader; Admins = $writer }
)
foreach ($entry in $roles) {
    $scope = ""$($account.Id)/blobServices/default/containers/$($entry.Container)""
    Set-PatchViceRole -ObjectId $readerGroup.Id -RoleName $entry.Readers -Scope $scope
    Set-PatchViceRole -ObjectId $operatorGroup.Id -RoleName $entry.Operators -Scope $scope
    Set-PatchViceRole -ObjectId $adminGroup.Id -RoleName $entry.Admins -Scope $scope
}

# The keys of the PCs are signed with the account key, which stays in memory.
$blobHost = ([Uri]$account.PrimaryEndpoints.Blob).Host
$endpointSuffix = $blobHost.Substring(""$StorageAccountName.blob."".Length)
$key = (Get-AzStorageAccountKey -ResourceGroupName $ResourceGroupName -Name $StorageAccountName)[0].Value
$storage = New-AzStorageContext -StorageAccountName $StorageAccountName -StorageAccountKey $key -Endpoint $endpointSuffix

$present = @(Get-AzRmStorageContainer -ResourceGroupName $ResourceGroupName -StorageAccountName $StorageAccountName |
    Where-Object { $_.Name -in 'pv-status', 'pv-control', 'pv-config' })
if ($present.Count -lt 3) {
    Write-Output 'Not all containers were created, so the addresses are left out.'
    return
}

# A stored access policy ends a key: delete or change the policy and every address made with it stops working.
Set-PatchViceAccessPolicy -Container 'pv-status' -PolicyName 'pv-pc-write' -Permission 'cw' -ExpiryTime $end -Context $storage
Set-PatchViceAccessPolicy -Container 'pv-control' -PolicyName 'pv-pc-read' -Permission 'r' -ExpiryTime $end -Context $storage
Set-PatchViceAccessPolicy -Container 'pv-config' -PolicyName 'pv-pc-read' -Permission 'r' -ExpiryTime $end -Context $storage

$now = (Get-Date).ToUniversalTime().ToString(""yyyy-MM-dd'T'HH:mm:ss'Z'"", [Globalization.CultureInfo]::InvariantCulture)
Set-PatchViceBlob -Container 'pv-control' -Name 'PatchVice-approvals.json' -Text ""{""""schema"""":1,""""generated"""":""""$now"""",""""approved"""":[]}"" -Context $storage -OnlyIfMissing
Set-PatchViceBlob -Container 'pv-control' -Name 'PatchVice-holds.json' -Text ""{""""schema"""":1,""""generated"""":""""$now"""",""""holds"""":[]}"" -Context $storage -OnlyIfMissing
Set-PatchViceBlob -Container 'pv-config' -Name 'PatchVice-settings.json' -Text ""{""""schema"""":1,""""generated"""":""""$now"""",""""by"""":""""setup"""",""""default"""":{},""""groups"""":{},""""devices"""":{}}"" -Context $storage -OnlyIfMissing

if ($clientId) {
    $description = [ordered]@{
        schema   = 1
        name     = $StoreName
        tenantId = $TenantId.ToLowerInvariant()
        clientId = $clientId
        groups   = [ordered]@{
            admins    = [ordered]@{ id = [string]$adminGroup.Id; name = $AdminsGroupName }
            operators = [ordered]@{ id = [string]$operatorGroup.Id; name = $OperatorsGroupName }
            readers   = [ordered]@{ id = [string]$readerGroup.Id; name = $ReadersGroupName }
        }
    }
    Set-PatchViceBlob -Container 'pv-config' -Name 'PatchVice-central.json' -Text ($description | ConvertTo-Json -Depth 4) -Context $storage
}

if ($WhatIfPreference) { return }

$addresses = @{}
foreach ($pair in @(
        @{ Name = 'status'; Container = 'pv-status'; Policy = 'pv-pc-write' },
        @{ Name = 'control'; Container = 'pv-control'; Policy = 'pv-pc-read' },
        @{ Name = 'config'; Container = 'pv-config'; Policy = 'pv-pc-read' })) {
    $token = New-AzStorageContainerSASToken -Name $pair.Container -Policy $pair.Policy -Protocol HttpsOnly -Context $storage
    $addresses[$pair.Name] = @{ Base = ""https://$blobHost/$($pair.Container)""; Query = '?' + $token.TrimStart('?') }
}

$text = @(
    'PatchVice central store: the policy values to set.',
    ""Keep this file safe. The addresses hold keys: whoever has them can send device reports and read approvals, holds and settings until $($end.ToString('yyyy-MM-dd'))."",
    '',
    'On the PCs (HKLM\SOFTWARE\Policies\PatchVice\Smart):',
    ""StatusDrop = $($addresses['status'].Base)$($addresses['status'].Query)"",
    ""ApprovalFeed = $($addresses['control'].Base)/PatchVice-approvals.json$($addresses['control'].Query)"",
    ""HoldFeed = $($addresses['control'].Base)/PatchVice-holds.json$($addresses['control'].Query)"",
    ""SettingsFeed = $($addresses['config'].Base)/PatchVice-settings.json$($addresses['config'].Query)"",
    '',
    'On the PCs of the administrators (HKLM\SOFTWARE\Policies\PatchVice):',
    ""CentralStore = https://$blobHost"",
    ""CentralClientId = $clientId"",
    ""CentralTenant = $($TenantId.ToLowerInvariant())"",
    ''
) -join ""`r`n""

$folder = $PSScriptRoot
if (-not $folder) { $folder = (Get-Location).ProviderPath }
$valuesFile = Join-Path -Path $folder -ChildPath 'PatchVice-central-values.txt'
$old = ''
if (Test-Path -LiteralPath $valuesFile) { $old = [IO.File]::ReadAllText($valuesFile) }
if (($old -cne $text) -and $PSCmdlet.ShouldProcess($valuesFile, 'Write the policy values, which include the keys of the PCs')) {
    [IO.File]::WriteAllText($valuesFile, $text)
}
Write-Output ""Done. The policy values are in $valuesFile. Keep that file safe, it holds the keys of the PCs.""
Write-Output ""Add people to the three groups. An administrator may have to consent to the app $appName in Entra before the first sign-in.""
";

        const string Share = @"#Requires -Version 5.1
#Requires -RunAsAdministrator
#Requires -Modules ActiveDirectory, SmbShare

<#
Sets up the central store of PatchVice on a file share. Read it before you run it.

Run it on the file server, as an administrator who may create groups in Active Directory. It makes the folders status,
control and config, three groups (kept when they exist), the NTFS rights and the share. What is already right is left
as it is, so it can be run again.

Run it with -WhatIf first to see what would change. Every change is asked for, one question each, unless you add
-Confirm:$false. A folder that holds anything other than status, control and config is refused, because the script
replaces the rights of the folder.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
@@PARAMS@@
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Resolve-PatchViceGroup {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param([Parameter(Mandatory = $true)][string]$Name)

    $found = @(Get-ADGroup -Filter ""SamAccountName -eq '$Name'"")
    if ($found.Count -gt 0) { return $found[0] }
    if ($PSCmdlet.ShouldProcess($Name, 'Create the group in Active Directory')) {
        $values = @{ Name = $Name; SamAccountName = $Name; GroupScope = 'Global'; GroupCategory = 'Security' }
        if ($GroupPath) { $values['Path'] = $GroupPath }
        # Read again, so that the SID is there.
        return Get-ADGroup -Identity (New-ADGroup @values -PassThru).DistinguishedName
    }
}

function New-PatchViceRule {
    param(
        [Parameter(Mandatory = $true)][string]$Sid,
        [Parameter(Mandatory = $true)][System.Security.AccessControl.FileSystemRights]$Rights,
        [string]$Inheritance = 'ContainerInherit, ObjectInherit',
        [string]$Propagation = 'None'
    )

    $identity = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $Sid
    New-Object -TypeName System.Security.AccessControl.FileSystemAccessRule -ArgumentList $identity, $Rights, $Inheritance, $Propagation, 'Allow'
}

function Get-PatchViceRuleText {
    param([Parameter(Mandatory = $true)]$Acl)

    $lines = $Acl.GetAccessRules($true, $false, [System.Security.Principal.SecurityIdentifier]) | ForEach-Object {
        '{0}|{1}|{2}|{3}|{4}' -f $_.IdentityReference.Value, [int]$_.FileSystemRights, [int]$_.InheritanceFlags, [int]$_.PropagationFlags, $_.AccessControlType
    }
    return (@($lines) | Sort-Object) -join ';'
}

# Replaces the rights of a folder with exactly the rules given, without inherited ones.
function Set-PatchViceAcl {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)][string]$Folder,
        [Parameter(Mandatory = $true)][object[]]$Rules
    )

    $wanted = New-Object -TypeName System.Security.AccessControl.DirectorySecurity
    $wanted.SetAccessRuleProtection($true, $false)
    foreach ($rule in $Rules) { $wanted.AddAccessRule($rule) }
    if (Test-Path -LiteralPath $Folder) {
        $current = Get-Acl -LiteralPath $Folder
        if ($current.AreAccessRulesProtected -and ((Get-PatchViceRuleText -Acl $current) -eq (Get-PatchViceRuleText -Acl $wanted))) { return }
    }
    if ($PSCmdlet.ShouldProcess($Folder, 'Set the NTFS rights')) {
        Set-Acl -LiteralPath $Folder -AclObject $wanted
    }
}

function Set-PatchViceFile {
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory = $true)][string]$File,
        [Parameter(Mandatory = $true)][string]$Text,
        [switch]$OnlyIfMissing
    )

    if (Test-Path -LiteralPath $File) {
        # Approvals, holds and settings that are there are the work of the administrators and are never replaced.
        if ($OnlyIfMissing) { return }
        if ([IO.File]::ReadAllText($File) -ceq $Text) { return }
    }
    if ($PSCmdlet.ShouldProcess($File, 'Write the file')) {
        [IO.File]::WriteAllText($File, $Text)
    }
}

# The script replaces the rights of the folder. A folder that holds anything else is not touched.
if (Test-Path -LiteralPath $Path) {
    $other = @(Get-ChildItem -LiteralPath $Path -Force | Where-Object { $_.Name -notin 'status', 'control', 'config' })
    if ($other.Count -gt 0) {
        throw ""The folder $Path holds other things than a PatchVice store, for example $($other[0].Name). The script sets the rights of the whole folder, so give it an empty folder or a folder of its own. Nothing was changed.""
    }
}

$domain = Get-ADDomain
$adminGroup = Resolve-PatchViceGroup -Name $AdminsGroupName
$operatorGroup = Resolve-PatchViceGroup -Name $OperatorsGroupName
$readerGroup = Resolve-PatchViceGroup -Name $ReadersGroupName
if (($null -eq $adminGroup) -or ($null -eq $operatorGroup) -or ($null -eq $readerGroup)) {
    Write-Output 'Not all groups were created, so the folders, rights and share are left out.'
    return
}

$admins = $adminGroup.SID.Value
$operators = $operatorGroup.SID.Value
$readers = $readerGroup.SID.Value
# Domain Computers: the PCs write their reports and read the lists as their own computer account.
$computers = $domain.DomainSID.Value + '-515'
$system = 'S-1-5-18'
$localAdmins = 'S-1-5-32-544'
# CREATOR OWNER: a PC may replace the report it made, and no other PC's.
$owner = 'S-1-3-0'

$folders = @($Path, (Join-Path -Path $Path -ChildPath 'status'), (Join-Path -Path $Path -ChildPath 'control'), (Join-Path -Path $Path -ChildPath 'config'))
foreach ($folder in $folders) {
    if ((-not (Test-Path -LiteralPath $folder)) -and $PSCmdlet.ShouldProcess($folder, 'Create the folder')) {
        New-Item -ItemType Directory -Path $folder | Out-Null
    }
}
if (-not (Test-Path -LiteralPath $folders[3])) {
    Write-Output 'The folders were not created, so the rights and the share are left out.'
    return
}

$always = @((New-PatchViceRule -Sid $system -Rights 'FullControl'), (New-PatchViceRule -Sid $localAdmins -Rights 'FullControl'))

Set-PatchViceAcl -Folder $Path -Rules ($always + @(
        (New-PatchViceRule -Sid $admins -Rights 'ReadAndExecute' -Inheritance 'None'),
        (New-PatchViceRule -Sid $operators -Rights 'ReadAndExecute' -Inheritance 'None'),
        (New-PatchViceRule -Sid $readers -Rights 'ReadAndExecute' -Inheritance 'None'),
        (New-PatchViceRule -Sid $computers -Rights 'ReadAndExecute' -Inheritance 'None')
    ))
# status: the PCs create files here and cannot list the folder or open another PC's report.
Set-PatchViceAcl -Folder $folders[1] -Rules ($always + @(
        (New-PatchViceRule -Sid $admins -Rights 'Modify'),
        (New-PatchViceRule -Sid $operators -Rights 'ReadAndExecute'),
        (New-PatchViceRule -Sid $readers -Rights 'ReadAndExecute'),
        (New-PatchViceRule -Sid $computers -Rights 'CreateFiles, ReadAttributes, ReadExtendedAttributes, Traverse, Synchronize' -Inheritance 'None'),
        (New-PatchViceRule -Sid $owner -Rights 'Modify' -Inheritance 'ObjectInherit' -Propagation 'InheritOnly')
    ))
Set-PatchViceAcl -Folder $folders[2] -Rules ($always + @(
        (New-PatchViceRule -Sid $admins -Rights 'Modify'),
        (New-PatchViceRule -Sid $operators -Rights 'Modify'),
        (New-PatchViceRule -Sid $readers -Rights 'ReadAndExecute'),
        (New-PatchViceRule -Sid $computers -Rights 'ReadAndExecute')
    ))
Set-PatchViceAcl -Folder $folders[3] -Rules ($always + @(
        (New-PatchViceRule -Sid $admins -Rights 'Modify'),
        (New-PatchViceRule -Sid $operators -Rights 'ReadAndExecute'),
        (New-PatchViceRule -Sid $readers -Rights 'ReadAndExecute'),
        (New-PatchViceRule -Sid $computers -Rights 'ReadAndExecute')
    ))

# The names of built-in accounts differ between languages, so they are looked up from their SIDs.
function Get-PatchViceAccountName {
    param([Parameter(Mandatory = $true)][string]$Sid)

    $identity = New-Object -TypeName System.Security.Principal.SecurityIdentifier -ArgumentList $Sid
    return $identity.Translate([System.Security.Principal.NTAccount]).Value
}

$netbios = $domain.NetBIOSName
$access = @(
    @{ Account = (Get-PatchViceAccountName -Sid $localAdmins); Right = 'Full' },
    @{ Account = ""$netbios\$($adminGroup.SamAccountName)""; Right = 'Change' },
    @{ Account = ""$netbios\$($operatorGroup.SamAccountName)""; Right = 'Change' },
    @{ Account = ""$netbios\$($readerGroup.SamAccountName)""; Right = 'Read' },
    @{ Account = (Get-PatchViceAccountName -Sid $computers); Right = 'Change' }
)

$share = Get-SmbShare -Name $ShareName -ErrorAction SilentlyContinue
if ($null -eq $share) {
    if ($PSCmdlet.ShouldProcess($ShareName, 'Create the share')) {
        $full = @($access | Where-Object { $_.Right -eq 'Full' } | ForEach-Object { $_.Account })
        $change = @($access | Where-Object { $_.Right -eq 'Change' } | ForEach-Object { $_.Account })
        $read = @($access | Where-Object { $_.Right -eq 'Read' } | ForEach-Object { $_.Account })
        New-SmbShare -Name $ShareName -Path $Path -FullAccess $full -ChangeAccess $change -ReadAccess $read | Out-Null
    }
}
else {
    if ($share.Path.TrimEnd('\') -ne $Path.TrimEnd('\')) { throw ""The share $ShareName points to another folder. Give the script another share name."" }
    $current = @(Get-SmbShareAccess -Name $ShareName)
    foreach ($entry in $access) {
        $have = @($current | Where-Object { ($_.AccountName -eq $entry.Account) -and ($_.AccessRight -eq $entry.Right) -and ($_.AccessControlType -eq 'Allow') })
        if (($have.Count -eq 0) -and $PSCmdlet.ShouldProcess($ShareName, ""Give $($entry.Account) the share right $($entry.Right)"")) {
            Grant-SmbShareAccess -Name $ShareName -AccountName $entry.Account -AccessRight $entry.Right -Force | Out-Null
        }
    }
    $everyone = Get-PatchViceAccountName -Sid 'S-1-1-0'
    if ((@($current | Where-Object { $_.AccountName -eq $everyone }).Count -gt 0) -and $PSCmdlet.ShouldProcess($ShareName, ""Remove the share right of $everyone"")) {
        Revoke-SmbShareAccess -Name $ShareName -AccountName $everyone -Force | Out-Null
    }
}

$now = (Get-Date).ToUniversalTime().ToString(""yyyy-MM-dd'T'HH:mm:ss'Z'"", [Globalization.CultureInfo]::InvariantCulture)
Set-PatchViceFile -File (Join-Path -Path $folders[2] -ChildPath 'PatchVice-approvals.json') -Text ""{""""schema"""":1,""""generated"""":""""$now"""",""""approved"""":[]}"" -OnlyIfMissing
Set-PatchViceFile -File (Join-Path -Path $folders[2] -ChildPath 'PatchVice-holds.json') -Text ""{""""schema"""":1,""""generated"""":""""$now"""",""""holds"""":[]}"" -OnlyIfMissing
Set-PatchViceFile -File (Join-Path -Path $folders[3] -ChildPath 'PatchVice-settings.json') -Text ""{""""schema"""":1,""""generated"""":""""$now"""",""""by"""":""""setup"""",""""default"""":{},""""groups"""":{},""""devices"""":{}}"" -OnlyIfMissing

$description = [ordered]@{
    schema   = 1
    name     = $StoreName
    tenantId = ''
    clientId = ''
    groups   = [ordered]@{
        admins    = [ordered]@{ id = ''; name = $AdminsGroupName }
        operators = [ordered]@{ id = ''; name = $OperatorsGroupName }
        readers   = [ordered]@{ id = ''; name = $ReadersGroupName }
    }
}
Set-PatchViceFile -File (Join-Path -Path $folders[3] -ChildPath 'PatchVice-central.json') -Text ($description | ConvertTo-Json -Depth 4)

$unc = ""\\$env:COMPUTERNAME.$($domain.DNSRoot)\$ShareName""
if ($UncRoot) { $unc = $UncRoot.TrimEnd('\') }
$text = @(
    'PatchVice central store: the policy values to set.',
    '',
    'On the PCs (HKLM\SOFTWARE\Policies\PatchVice\Smart):',
    ""StatusDrop = $unc\status"",
    ""ApprovalFeed = $unc\control\PatchVice-approvals.json"",
    ""HoldFeed = $unc\control\PatchVice-holds.json"",
    ""SettingsFeed = $unc\config\PatchVice-settings.json"",
    '',
    'On the PCs of the administrators (HKLM\SOFTWARE\Policies\PatchVice):',
    ""CentralStore = $unc"",
    ''
) -join ""`r`n""

$folder = $PSScriptRoot
if (-not $folder) { $folder = (Get-Location).ProviderPath }
$valuesFile = Join-Path -Path $folder -ChildPath 'PatchVice-central-values.txt'
Set-PatchViceFile -File $valuesFile -Text $text
Write-Output ""Done. The policy values are in $valuesFile.""
Write-Output 'Add people to the three groups. A new membership counts from their next sign-in to Windows.'
";
    }
}
