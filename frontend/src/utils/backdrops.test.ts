import { expect, it } from 'vitest';

// The Push Notification box had a backdrop class with no styles, so it opened inside the menu and pushed it out of shape
it('gives every box and side panel a backdrop that covers the page', () => {
  const files = import.meta.glob<string>(['../components/**/*.tsx', '../pages/**/*.tsx', '!**/*.test.tsx'], {
    query: '?raw',
    import: 'default',
    eager: true,
  });
  const backdrops = Object.entries(files).flatMap(([file, code]) =>
    (code.match(/className="[^"]*"\s+data-dismiss/g) ?? []).map((found) => `${file} ${found}`)
  );
  expect(backdrops.length).toBeGreaterThan(20);
  expect(backdrops.filter((b) => !/className="(overlay|overlay-center|overlay overlay-center)"/.test(b))).toEqual([]);
});
