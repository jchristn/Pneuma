import { describe, it, expect } from 'vitest';
import { fieldApplies, formToSettings, guidanceFor, settingsToForm } from './crawlUtils';

const server = { dependsOn: 'provider', dependsOnValues: ['PostgreSql', 'MySql', 'SqlServer'] };
const fields = [
  { name: 'provider', kind: 'choice', default: 'PostgreSql' },
  { name: 'hostname', kind: 'string', ...server },
  { name: 'port', kind: 'integer', default: null, ...server },
  { name: 'password', kind: 'secret', ...server },
  { name: 'filename', kind: 'string', dependsOn: 'provider', dependsOnValues: ['Sqlite'] },
  { name: 'query', kind: 'string' }
];
const shown = (values) => fields.filter((f) => fieldApplies(f, values)).map((f) => f.name);

describe('crawl settings form', () => {
  it('shows only the fields that apply to the chosen database', () => {
    expect(shown(settingsToForm(fields, null))).toEqual(['provider', 'hostname', 'port', 'password', 'query']);
    expect(shown({ provider: 'Sqlite' })).toEqual(['provider', 'filename', 'query']);
  });

  it('sends only the fields that apply and leaves an empty port out', () => {
    const values = { provider: 'PostgreSql', hostname: 'db', port: '', password: 'x', filename: '/left/over.db', query: 'SELECT 1' };
    expect(formToSettings(fields, values)).toEqual({ provider: 'PostgreSql', hostname: 'db', password: 'x', query: 'SELECT 1' });
    expect(formToSettings(fields, { ...values, port: '6543' }).port).toBe(6543);
    expect(formToSettings(fields, { ...values, provider: 'Sqlite' })).toEqual({ provider: 'Sqlite', filename: '/left/over.db', query: 'SELECT 1' });
  });

  it('offers the guidance of the chosen database, and guidance that always applies', () => {
    const query = { guidance: [{ title: 'MySQL', dependsOn: 'provider', dependsOnValue: 'MySql' }, { title: 'SQLite', dependsOn: 'provider', dependsOnValue: 'Sqlite' }] };
    expect(guidanceFor(query, { provider: 'Sqlite' }).map((g) => g.title)).toEqual(['SQLite']);
    expect(guidanceFor({ guidance: [{ title: 'Always' }] }, {}).length).toBe(1);
    expect(guidanceFor({ name: 'x' }, {})).toEqual([]);
  });
});
