import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { TopologyDiagram } from './PlatformDiagrams';
import { TOPOLOGY_NODES } from '../../docs/docsData';

describe('TopologyDiagram', () => {
  it('has inspector details for every node it draws, and draws every documented node', () => {
    const onSelect = vi.fn();
    const host = document.createElement('div');
    const root = createRoot(host);
    act(() => root.render(<TopologyDiagram health={null} selectedNodeId="ca-admin" onSelectNode={onSelect} />));
    host.querySelectorAll('[role="button"]').forEach((n) => act(() => n.dispatchEvent(new MouseEvent('click', { bubbles: true }))));
    act(() => root.unmount());

    const drawn = onSelect.mock.calls.map((c) => c[0] as string);
    expect(drawn.filter((id) => !TOPOLOGY_NODES[id])).toEqual([]);
    expect(Object.keys(TOPOLOGY_NODES).filter((id) => !drawn.includes(id))).toEqual([]);
  });
});
