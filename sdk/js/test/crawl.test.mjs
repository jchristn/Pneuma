#!/usr/bin/env node
/**
 * Offline tests for the crawl plan methods. A loopback HTTP server records what the SDK sends, so no Pneuma server is
 * needed: each application crawler's settings are sent as given, and an error status throws PneumaError.
 *
 * Usage: node test/crawl.test.mjs
 */

import assert from 'node:assert/strict';
import http from 'node:http';
import { PneumaClient, PneumaError } from '../src/index.js';

const PLANS = {
    SharePoint: { sharePoint: { tenantId: 'contoso.example', clientId: 'app-1', clientSecret: 's', sites: ['https://contoso.example/sites/hr'] } },
    Sql: { sql: { provider: 'PostgreSql', hostname: 'db', databaseName: 'hr', username: 'reader', password: 's', query: 'SELECT * FROM staff', keyColumn: 'id', mode: 'Mapping', mapping: { nodeType: 'Person', nameColumn: 'name', edges: [{ edgeType: 'WORKS_FOR', targetNodeType: 'Organization', targetKeyColumn: 'dept' }] } } },
    Confluence: { confluence: { baseUrl: 'https://site.example', email: 'reader@site.example', apiToken: 's', spaces: ['HR'], includeAttachments: true } },
    Jira: { jira: { baseUrl: 'https://site.example', email: 'reader@site.example', apiToken: 's', projects: ['HR'] } },
    ServiceNow: { serviceNow: { baseUrl: 'https://desk.example', authentication: 'OAuth', clientId: 'app-1', clientSecret: 's', tables: ['kb_knowledge'] } }
};

const recorded = [];
const server = http.createServer((req, res) => {
    const chunks = [];
    req.on('data', (c) => chunks.push(c));
    req.on('end', () => {
        const body = chunks.length ? JSON.parse(Buffer.concat(chunks).toString()) : null;
        recorded.push({ method: req.method, url: req.url, body });
        const refused = req.url.includes('/sub_missing/');
        res.writeHead(refused ? 404 : 200, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify(refused ? { error: 'NotFound', message: 'Subject not found.' } : { id: 'cpl_1', ...body }));
    });
});

await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
const client = new PneumaClient(`http://127.0.0.1:${server.address().port}`, 'tok');
let failures = 0;

async function step(name, fn) {
    try {
        await fn();
        console.log(`  [PASS] ${name}`);
    } catch (err) {
        failures++;
        console.log(`  [FAIL] ${name}: ${err.message}`);
    }
}

for (const [type, settings] of Object.entries(PLANS)) {
    await step(`createCrawlPlan, testCrawlPlanDraft, and updateCrawlPlan send ${type} settings`, async () => {
        const plan = { name: type, type, ...settings };
        const created = await client.createCrawlPlan('sub_1', plan);
        assert.equal(created.type, type);
        assert.deepEqual(recorded.at(-1), { method: 'POST', url: '/v1.0/subjects/sub_1/crawl-plans', body: plan });
        await client.testCrawlPlanDraft(plan, 'cpl_1');
        assert.deepEqual(recorded.at(-1), { method: 'POST', url: '/v1.0/crawl-plans/test?fromPlanId=cpl_1', body: plan });
        await client.updateCrawlPlan('cpl_1', plan);
        assert.deepEqual(recorded.at(-1), { method: 'PUT', url: '/v1.0/crawl-plans/cpl_1', body: plan });
    });
}

await step('an unknown subject throws PneumaError', async () => {
    await assert.rejects(() => client.createCrawlPlan('sub_missing', { name: 'x', type: 'Web' }), (err) => err instanceof PneumaError && err.status === 404);
});

server.close();
console.log(failures === 0 ? 'Crawl plan tests passed.' : `${failures} crawl plan test(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
