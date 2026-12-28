// @vitest-environment jsdom
import { expect, it } from 'vitest';
import { moveKind } from './motion';

const MENU = ['/', '/accounts', '/calendar', '/cases', '/custom/news', '/calendar-admin'];

it.each([
  ['a customer opens from its row', '/accounts', '/accounts/a1', false, null, 'in'],
  ['a customer opens from Home', '/', '/accounts/a1', false, null, 'in'],
  ['a customer opens from a case', '/cases/c1', '/accounts/a1', false, null, 'in'],
  ['the link back to the list folds the customer away', '/accounts/a1', '/accounts', false, null, 'out'],
  ['the browser going back folds it away', '/accounts/a1', '/', true, null, 'out'],
  ['the browser going forward opens it again', '/accounts', '/accounts/a1', true, null, 'in'],
  ['further down the menu', '/', '/cases', false, MENU, 'down'],
  ['further up the menu', '/cases', '/accounts', false, MENU, 'up'],
  ['the menu, from inside a customer', '/accounts/a1', '/calendar', false, MENU, 'down'],
  ['a page whose address starts like another one', '/custom/news', '/calendar-admin', false, MENU, 'down'],
  ['back up from it', '/calendar-admin', '/calendar', false, MENU, 'up'],
] as const)('%s', (_name, from, to, back, menu, kind) => {
  expect(moveKind(from, to, back, menu && [...menu])).toBe(kind);
});
