PatchVice @VERSION@: policy templates (ADMX and ADML)

This package has two copies of the same policies. They set the same registry values
(HKLM\SOFTWARE\Policies\PatchVice). Only the name that identifies the template differs.

GPO (Active Directory group policy)
  GPO\PatchVice.admx
  GPO\en-US\PatchVice.adml
  Copy both files into the Central Store (\\<domain>\SYSVOL\<domain>\Policies\PolicyDefinitions,
  and its en-US folder) and replace the old ones. Or copy them to C:\Windows\PolicyDefinitions on the
  PC where you edit policies.
  The name of the template (the namespace Baldissera88.Policies.PatchVice) stays the same in every
  version, so the new file replaces the old one and your settings stay. Every version holds all
  the policies of the earlier versions (a superset), so nothing is lost.
  Found under Computer Configuration > Administrative Templates > PatchVice.

Intune (Devices > Configuration > Import ADMX)
  Intune\PatchVice-@MM@.admx
  Intune\en-US\PatchVice-@MM@.adml
  Intune keeps an imported template by its name and does not replace it in place, so each version
  has its own name (the namespace Baldissera88.Policies.PatchVice.v@MM_@). To move to a new version:
    1. Import the new PatchVice-@MM@.admx and its .adml next to the old one.
    2. Make your configuration profiles with the new template (same settings, same values) and
       assign them in place of the old profiles.
    3. When no profile uses the old template any more, delete the old one.
  Intune allows at most 20 imported ADMX files, so delete old versions when you are done.
  Only the en-US language file is accepted. The .adml must have the same file name as the .admx.
  If you only use a few settings, you can also set the same registry values with a custom
  profile or a settings catalog; the names and values are in the policy table of the README.

New in 1.5
  Under PatchVice > Approve first (HKLM\SOFTWARE\Policies\PatchVice\Smart):
    Require approval before updates install         RequireApproval
    Approval list                                   ApprovalFeed
    Days to use the last good approval list         ApprovalFeedMaxAgeDays
    Rings that need approval                        ApprovalRings
  Under PatchVice > Central store, for the PCs that are updated (the same key, ...\Smart):
    Place for the status report of each PC          StatusDrop
    Central settings                                SettingsFeed
    Days to use the last good central settings      SettingsFeedMaxAgeDays
    Group of this PC in the central settings        CentralGroup
  Under PatchVice > Central store, for the PC of an administrator (HKLM\SOFTWARE\Policies\PatchVice):
    Central store of the administrator              CentralStore
    Client ID for the sign-in to the central store  CentralClientId
    Tenant for the sign-in to the central store     CentralTenant
  Central settings apply only when no policy under PatchVice > Smart updates is configured.
  An address with a SAS is a secret: give the SAS as few rights as the policy text says.

New in 1.6
  No new policies. The templates of 1.5 still fit. Only the help text of Hold feed of the fleet
  (HoldFeed) now also describes the pause of all updates.

Which policies are new?
  The section Policies of the version in CHANGELOG.md lists the policies that are new. When it
  lists any, import the new template. When it lists none, the template of the earlier version
  is still right.

Files in this package for version @VERSION@ (template revision @MM@).
