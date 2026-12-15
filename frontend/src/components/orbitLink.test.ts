import { describe, expect, it } from 'vitest';
import { orbitAccountUrl } from './orbitLink';

const id = '3F2504E0-4F89-11D3-9A0C-0305E82C3301';

describe('orbitAccountUrl', () => {
  it('links to ORBIT with the account id after #account=', () => {
    expect(orbitAccountUrl('https://orbit.example/northstar/index.html', id)).toBe(
      'https://orbit.example/northstar/index.html#account=3f2504e0-4f89-11d3-9a0c-0305e82c3301',
    );
  });

  it('replaces anything already after the #', () => {
    expect(orbitAccountUrl('https://orbit.example/northstar/index.html#old', id)).toContain('#account=3f2504e0');
  });

  it('allows ORBIT on this PC for testing', () => {
    expect(orbitAccountUrl('http://localhost:8797/northstar/index.html', id)).toContain('localhost:8797');
  });

  it('gives no link without ORBIT, for a made-up id, or to anything but https', () => {
    expect(orbitAccountUrl(null, id)).toBeNull();
    expect(orbitAccountUrl('https://orbit.example/', 'acc-1')).toBeNull();
    expect(orbitAccountUrl('https://orbit.example/', undefined)).toBeNull();
    expect(orbitAccountUrl('http://orbit.example/', id)).toBeNull();
    expect(orbitAccountUrl('javascript:alert(1)', id)).toBeNull();
    expect(orbitAccountUrl('not a url', id)).toBeNull();
  });
});
