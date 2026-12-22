import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { useRecordDraft } from './useRecordDraft';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

type Rec = { id: string; name: string };

describe('useRecordDraft', () => {
  let root: Root;
  let api: ReturnType<typeof useRecordDraft<Rec>>;
  const Probe = ({ source }: { source: Rec }) => {
    api = useRecordDraft(source);
    return null;
  };
  const load = (source: Rec) => act(() => root.render(<Probe source={source} />));
  const type = (name: string) =>
    act(() => {
      api.setDraft({ id: api.draft!.id, name });
      api.setDirty(true);
    });

  beforeEach(() => {
    root = createRoot(document.createElement('div'));
    load({ id: 'a', name: 'Saved' });
  });
  afterEach(() => act(() => root.unmount()));

  it('follows a refreshed record while there are no edits', () => {
    load({ id: 'a', name: 'From server' });
    expect(api.draft?.name).toBe('From server');
  });

  it('keeps unsaved edits through a refresh, and only warns if the record really changed', () => {
    type('Typed');
    load({ id: 'a', name: 'Saved' });
    expect(api.changedElsewhere).toBe(false);
    load({ id: 'a', name: 'From server' });
    expect(api.draft?.name).toBe('Typed');
    expect(api.dirty).toBe(true);
    expect(api.changedElsewhere).toBe(true);
  });

  it('starts again for a different record', () => {
    type('Typed');
    load({ id: 'b', name: 'Other' });
    expect(api.draft).toEqual({ id: 'b', name: 'Other' });
    expect(api.dirty).toBe(false);
  });

  it('takes the saved record after a save', () => {
    type('Typed');
    const sent = api.draft!;
    load({ id: 'a', name: 'Typed (server)' });
    act(() => api.markSaved(sent));
    expect(api.draft?.name).toBe('Typed (server)');
    expect(api.dirty).toBe(false);
  });

  it('keeps what was typed while the save was in flight', () => {
    type('Typed');
    const sent = api.draft!;
    type('Typed more');
    load({ id: 'a', name: 'Typed' });
    act(() => api.markSaved(sent));
    expect(api.draft?.name).toBe('Typed more');
    expect(api.dirty).toBe(true);
  });
});
