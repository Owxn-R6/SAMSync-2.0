// Two-way datasets start read-only, so adding one to pull data never starts writing back. Write-back is picked by hand.
// KEEP IN STEP with BuildDatasetEntity in backend/Admin.Api/Controllers/ConnectionDatasetsController.cs
export function readOnlyByDefault(catalogDirection: string | null | undefined): string {
  if (!catalogDirection || catalogDirection === 'Bidirectional') return 'Inbound';
  return catalogDirection;
}
