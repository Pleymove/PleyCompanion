// Applies a vault pass (NoteVaultReconciler) to Pley Notes, on the interface thread where the store lives. Each change
// to a note's text is applied only if the note is still as the pass saw it: something typed in the meantime is never
// overwritten (the next pass sees both changes and keeps both). A link is always applied, so the next pass knows what
// the vault now holds.

using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PersonalSpace;

public sealed record NoteVaultApplied(int Applied, int Postponed);

public static class NoteVaultApply
{
    public static NoteVaultApplied To(PleyNotesStore store, IEnumerable<NoteVaultAction> actions)
    {
        var applied = 0;
        var postponed = 0;
        foreach (var action in actions)
        {
            var done = action switch
            {
                NoteVaultLinkAction link => store.SetVaultLink(link.NoteId, link.Link),
                NoteVaultImportAction import => store.ImportFromVault(import.NoteId, note => NoteVaultFormat.NoteHash(note) == import.ExpectedHash,
                    import.Title, import.Content, import.Favorite, import.Modified, import.Link),
                NoteVaultCreateAction create => Create(store, create),
                NoteVaultBinAction bin => store.Find(bin.NoteId) is { IsDeleted: false } note && NoteVaultFormat.NoteHash(note) == bin.ExpectedHash
                    && store.SetVaultLink(bin.NoteId, null) && store.MoveToBin(bin.NoteId),
                _ => false,
            };
            if (done) applied++;
            else postponed++;
        }
        return new(applied, postponed);
    }

    private static bool Create(PleyNotesStore store, NoteVaultCreateAction create)
    {
        if (create.RestoresFromBin && store.Find(create.NoteId) is { IsDeleted: true })
        {
            store.Restore(create.NoteId);
            return store.ImportFromVault(create.NoteId, _ => true, create.Title, create.Content, create.Favorite, create.Modified, create.Link);
        }
        return store.CreateFromVault(create.NoteId, create.Title, create.Content, create.Favorite, create.Origin, create.Created, create.Modified, create.Link) is not null;
    }
}
