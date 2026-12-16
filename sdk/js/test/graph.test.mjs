#!/usr/bin/env node
/**
 * Offline tests for the graph explorer, graph curation, entity resolution, provenance, audit verification, and health probe methods.
 * A loopback HTTP server records what the SDK sends and answers with canned JSON, so no Pneuma server is needed.
 *
 * Usage: node test/graph.test.mjs
 */

import assert from 'node:assert/strict';
import http from 'node:http';
import { PneumaClient, PneumaError } from '../src/index.js';

const recorded = [];
let nextStatus = 200;
let nextBody = {};

const server = http.createServer((req, res) => {
    const chunks = [];
    req.on('data', (c) => chunks.push(c));
    req.on('end', () => {
        const url = new URL(req.url, 'http://127.0.0.1');
        const text = Buffer.concat(chunks).toString();
        recorded.push({ method: req.method, path: url.pathname, query: url.searchParams, auth: req.headers.authorization, body: text ? JSON.parse(text) : null });
        if (nextStatus === 204) {
            res.writeHead(204);
            res.end();
            return;
        }
        res.writeHead(nextStatus, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify(nextBody));
    });
});

await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
const client = new PneumaClient(`http://127.0.0.1:${server.address().port}`, 'tok');
let failures = 0;

function respond(body, status = 200) {
    nextBody = body;
    nextStatus = status;
}

async function step(name, fn) {
    try {
        await fn();
        console.log(`  [PASS] ${name}`);
    } catch (err) {
        failures++;
        console.log(`  [FAIL] ${name}: ${err.message}`);
    }
}

await step('listSubjectGraphNodes sends filters and paging', async () => {
    respond({ objects: [{ id: 'n1', name: 'Ada Lovelace' }], totalRecords: 1, endOfResults: true });
    const page = await client.listSubjectGraphNodes('sub 1', { type: 'Person', q: 'ada', includeSystem: true, maxResults: 25 });
    const sent = recorded.at(-1);
    assert.equal(sent.method, 'GET');
    assert.equal(sent.path, '/v1.0/subjects/sub%201/graph/nodes');
    assert.equal(sent.query.get('type'), 'Person');
    assert.equal(sent.query.get('q'), 'ada');
    assert.equal(sent.query.get('includeSystem'), 'true');
    assert.equal(sent.query.get('maxResults'), '25');
    assert.equal(sent.auth, 'Bearer tok');
    assert.equal(page.objects[0].name, 'Ada Lovelace');
});

await step('graph explorer reads', async () => {
    respond({ subjectId: 'sub_1', nodeTypes: [{ type: 'Person', count: 3 }], truncated: false });
    assert.equal((await client.getSubjectGraphTypes('sub_1')).nodeTypes[0].count, 3);
    assert.equal(recorded.at(-1).path, '/v1.0/subjects/sub_1/graph/types');

    respond({ nodes: [], edges: [] });
    await client.getGraphSubgraph('n1', { depth: 2, maxNodes: 50 });
    assert.equal(recorded.at(-1).path, '/v1.0/graph/nodes/n1/subgraph');
    assert.equal(recorded.at(-1).query.get('depth'), '2');
    assert.equal(recorded.at(-1).query.get('maxNodes'), '50');

    respond({ found: true, nodes: [{ id: 'n1' }, { id: 'n2' }], edges: [{ id: 'e1' }], visited: 7 });
    const path = await client.findGraphPath('n1', 'n2');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/path');
    assert.equal(recorded.at(-1).query.get('from'), 'n1');
    assert.equal(recorded.at(-1).query.get('to'), 'n2');
    assert.equal(recorded.at(-1).query.get('maxDepth'), '4');
    assert.equal(path.visited, 7);

    respond({ nodeId: 'n1', curated: false, sources: [], excerpts: [] });
    await client.getGraphNodeProvenance('n1');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/nodes/n1/provenance');
});

await step('graph curation writes', async () => {
    respond({ id: 'n1' }, 201);
    await client.createGraphNode({ subjectId: 'sub_1', nodeType: 'Person', name: 'Ada', reason: 'missing' });
    assert.equal(recorded.at(-1).method, 'POST');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/nodes');
    assert.deepEqual(recorded.at(-1).body, { subjectId: 'sub_1', nodeType: 'Person', name: 'Ada', reason: 'missing' });

    respond({ id: 'n1' });
    await client.updateGraphNode('n1', { name: 'Ada Lovelace', reason: 'full name' });
    assert.equal(recorded.at(-1).method, 'PUT');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/nodes/n1');
    assert.deepEqual(recorded.at(-1).body, { name: 'Ada Lovelace', reason: 'full name' });

    respond({ id: 'gedit_1', operation: 'Delete' });
    await client.deleteGraphNode('n1', { suppress: true, reason: 'duplicate' });
    assert.equal(recorded.at(-1).method, 'DELETE');
    assert.equal(recorded.at(-1).query.get('suppress'), 'true');
    assert.equal(recorded.at(-1).query.get('reason'), 'duplicate');

    respond({ id: 'e1' }, 201);
    await client.createGraphEdge({ fromNodeId: 'n1', toNodeId: 'n2', edgeType: 'KNOWS', confidence: 0.9 });
    assert.equal(recorded.at(-1).path, '/v1.0/graph/edges');
    assert.equal(recorded.at(-1).body.confidence, 0.9);

    respond({ id: 'e1' });
    await client.updateGraphEdge('e1', { edgeType: 'MENTORED' });
    assert.equal(recorded.at(-1).method, 'PUT');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/edges/e1');

    respond({ id: 'gedit_2' });
    await client.deleteGraphEdge('e1');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/edges/e1');
    assert.equal(recorded.at(-1).query.get('suppress'), 'true');
    await client.deleteGraphEdge('e1', { suppress: false });
    assert.equal(recorded.at(-1).query.get('suppress'), 'false');
});

await step('graph edits and suppressions', async () => {
    respond({ objects: [{ id: 'gedit_1' }] });
    await client.listGraphEdits('sub_1', { entityId: 'n1', maxResults: 10 });
    assert.equal(recorded.at(-1).path, '/v1.0/subjects/sub_1/graph/edits');
    assert.equal(recorded.at(-1).query.get('entityId'), 'n1');

    respond({ id: 'gedit_1' });
    await client.getGraphEdit('gedit_1');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/edits/gedit_1');

    respond({ id: 'gedit_3', revertsEditId: 'gedit_1' });
    const revert = await client.revertGraphEdit('gedit_1', 'mistake');
    assert.equal(recorded.at(-1).method, 'POST');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/edits/gedit_1/revert');
    assert.deepEqual(recorded.at(-1).body, { reason: 'mistake' });
    assert.equal(revert.revertsEditId, 'gedit_1');

    respond({ objects: [] });
    await client.listGraphSuppressions('sub_1', { skip: 0, maxResults: 100 });
    assert.equal(recorded.at(-1).path, '/v1.0/subjects/sub_1/graph/suppressions');

    respond(null, 204);
    assert.equal(await client.deleteGraphSuppression('gsup_1'), null);
    assert.equal(recorded.at(-1).method, 'DELETE');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/suppressions/gsup_1');
});

await step('node merge and entity resolution review queue', async () => {
    respond({ id: 'gedit_4', entityId: 'n2', operation: 'Merge' });
    const merge = await client.mergeGraphNode('n2', 'n1', 'same person');
    assert.equal(recorded.at(-1).method, 'POST');
    assert.equal(recorded.at(-1).path, '/v1.0/graph/nodes/n2/merge');
    assert.deepEqual(recorded.at(-1).body, { intoNodeId: 'n1', reason: 'same person' });
    assert.equal(merge.operation, 'Merge');
    await client.mergeGraphNode('n2', 'n1');
    assert.deepEqual(recorded.at(-1).body, { intoNodeId: 'n1' });

    const resolution = { id: 'eres_1', subjectId: 'sub_1', nodeType: 'Person', candidateName: 'A. Lovelace', matchedNodeId: 'n1', score: 0.82, method: 'Similarity', decision: 'Review', decidedUtc: null };
    respond({ objects: [resolution], totalRecords: 1, endOfResults: true });
    const queue = await client.listEntityResolutions('sub_1', { decision: 'Review', skip: 0, maxResults: 10 });
    assert.equal(recorded.at(-1).method, 'GET');
    assert.equal(recorded.at(-1).path, '/v1.0/subjects/sub_1/entity-resolutions');
    assert.equal(recorded.at(-1).query.get('decision'), 'Review');
    assert.equal(recorded.at(-1).query.get('skip'), '0');
    assert.equal(recorded.at(-1).query.get('maxResults'), '10');
    assert.equal(queue.objects[0].score, 0.82);
    await client.listEntityResolutions('sub_1');
    assert.equal(recorded.at(-1).query.has('decision'), false);

    respond(resolution);
    await client.getEntityResolution('eres_1');
    assert.equal(recorded.at(-1).method, 'GET');
    assert.equal(recorded.at(-1).path, '/v1.0/entity-resolutions/eres_1');

    respond({ ...resolution, decision: 'Merged', editId: 'gedit_5' });
    const merged = await client.mergeEntityResolution('eres_1', 'confirmed');
    assert.equal(recorded.at(-1).method, 'POST');
    assert.equal(recorded.at(-1).path, '/v1.0/entity-resolutions/eres_1/merge');
    assert.deepEqual(recorded.at(-1).body, { reason: 'confirmed' });
    assert.equal(merged.decision, 'Merged');

    respond({ ...resolution, decision: 'Distinct' });
    const distinct = await client.markEntityResolutionDistinct('eres_1');
    assert.equal(recorded.at(-1).path, '/v1.0/entity-resolutions/eres_1/distinct');
    assert.deepEqual(recorded.at(-1).body, {});
    assert.equal(distinct.decision, 'Distinct');
});

await step('revert conflict throws PneumaError 409', async () => {
    respond({ error: 'Conflict', message: 'The edit was already reverted.' }, 409);
    await assert.rejects(() => client.revertGraphEdit('gedit_1'), (err) => {
        assert.ok(err instanceof PneumaError);
        assert.equal(err.status, 409);
        return true;
    });
});

await step('provenance and audit verification', async () => {
    respond({ subjectId: 'sub_1', checked: 1, matched: 1, results: [{ jobId: 'job_1', status: 'Match' }] });
    const verify = await client.verifySubjectProvenance('sub_1', { skip: 0, maxResults: 20 });
    assert.equal(recorded.at(-1).method, 'POST');
    assert.equal(recorded.at(-1).path, '/v1.0/subjects/sub_1/provenance/verify');
    assert.equal(recorded.at(-1).query.get('maxResults'), '20');
    assert.equal(verify.results[0].status, 'Match');

    respond({ valid: true, checked: 42, unsealedCount: 0 });
    await client.verifyAuditChain({ fromSequence: 1, maxRecords: 500 });
    assert.equal(recorded.at(-1).path, '/v1.0/audit/verify');
    assert.equal(recorded.at(-1).query.get('fromSequence'), '1');
    assert.equal(recorded.at(-1).query.get('maxRecords'), '500');
});

await step('health probes; ready returns the 503 body', async () => {
    respond({ status: 'live' });
    assert.equal((await client.healthLive()).status, 'live');
    assert.equal(recorded.at(-1).path, '/v1.0/api/health/live');
    assert.equal(recorded.at(-1).auth, undefined);

    respond({ status: 'starting', reason: 'Migrations running.' }, 503);
    const ready = await client.healthReady();
    assert.equal(recorded.at(-1).path, '/v1.0/api/health/ready');
    assert.equal(ready.status, 'starting');
    assert.equal(ready.reason, 'Migrations running.');
});

server.close();
console.log(failures === 0 ? 'Graph tests passed.' : `${failures} graph test(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
