import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';

import {
    applyDiffToIssueBody,
    cleanupOldCaches,
    computeSha256Hex,
    formatUtcMinuteTimestamp,
    isForceIssue,
    isValidParserPath,
    loadLatestEtags,
    parseIssueBody,
    renderIssueBody,
    run,
    saveLatestEtags,
} from './update-docparser-issues.mjs';

function createFakeCore() {
    const logs = {
        info: [],
        debug: [],
        warning: [],
        error: [],
        failed: [],
        groups: [],
    };

    return {
        logs,
        info(message) {
            logs.info.push(message);
        },
        debug(message) {
            logs.debug.push(message);
        },
        warning(message) {
            logs.warning.push(message);
        },
        error(message) {
            logs.error.push(message);
        },
        setFailed(message) {
            logs.failed.push(message);
        },
        startGroup(name) {
            logs.groups.push(`start:${name}`);
        },
        endGroup() {
            logs.groups.push('end');
        },
    };
}

function createTempWorkspace() {
    return fs.mkdtempSync(path.join(os.tmpdir(), 'sa-docparser-test-'));
}

function createContext(overrides = {}) {
    return {
        repo: { owner: 'StreamActions', repo: 'StreamActions' },
        serverUrl: 'https://github.com',
        runId: '42',
        eventName: 'schedule',
        payload: {},
        ...overrides,
    };
}

test('isValidParserPath accepts valid nested parser names and rejects traversal', () => {
    const parsersRoot = path.resolve('/repo/DocParser/parsers');

    const valid = isValidParserPath('twitch/helix_reference', parsersRoot);
    assert.equal(valid.valid, true);
    assert.equal(valid.resolvedPath, path.resolve(parsersRoot, 'twitch/helix_reference.py'));

    assert.deepEqual(isValidParserPath('../escape', parsersRoot), {
        valid: false,
        reason: 'invalid-name',
        resolvedPath: null,
    });
    assert.deepEqual(isValidParserPath('/etc/passwd', parsersRoot), {
        valid: false,
        reason: 'invalid-name',
        resolvedPath: null,
    });
    assert.deepEqual(isValidParserPath('twitch/bad name', parsersRoot), {
        valid: false,
        reason: 'invalid-name',
        resolvedPath: null,
    });
});

test('isForceIssue handles schedule, string booleans, and native booleans', () => {
    assert.equal(isForceIssue(createContext()), false);
    assert.equal(
        isForceIssue(createContext({ eventName: 'workflow_dispatch', payload: { inputs: { forceIssue: 'false' } } })),
        false,
    );
    assert.equal(
        isForceIssue(createContext({ eventName: 'workflow_dispatch', payload: { inputs: { forceIssue: 'TRUE' } } })),
        true,
    );
    assert.equal(
        isForceIssue(createContext({ eventName: 'workflow_dispatch', payload: { inputs: { forceIssue: true } } })),
        true,
    );
});

test('formatUtcMinuteTimestamp and computeSha256Hex produce expected outputs', () => {
    assert.equal(formatUtcMinuteTimestamp(new Date('2026-04-05T06:07:08.999Z')), '2026-04-05T06:07Z');
    assert.equal(
        computeSha256Hex('abc'),
        'BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD',
    );
});

test('loadLatestEtags and saveLatestEtags handle missing, valid, and corrupt files', () => {
    const workDir = createTempWorkspace();
    try {
        const core = createFakeCore();
        const etagsPath = path.join(workDir, 'latest_etags.json');

        assert.deepEqual(loadLatestEtags(fs, etagsPath, core), {});
        assert.ok(core.logs.info.includes('No existing etags found'));

        saveLatestEtags(fs, etagsPath, { 'Twitch API': { 10: 'ABC' } }, core);
        assert.deepEqual(loadLatestEtags(fs, etagsPath, core), { 'Twitch API': { 10: 'ABC' } });

        fs.writeFileSync(etagsPath, '{not json', 'utf8');
        assert.deepEqual(loadLatestEtags(fs, etagsPath, core), {});
        assert.ok(core.logs.warning.some((line) => line.includes('Failed to parse')));
    } finally {
        fs.rmSync(workDir, { recursive: true, force: true });
    }
});

test('parseIssueBody preserves sections, checkboxes, removal dates, and names ending near nbsp separator', () => {
    const core = createFakeCore();
    const markdown = [
        'Global tracking note',
        '',
        '# [Twitch API](https://dev.twitch.tv/docs/api/reference/)',
        'ETag: OLDHASH',
        'Date: 2026-01-01T00:00Z',
        'Section intro line',
        '',
        '### Users',
        '- [x] [Get Users](https://dev.twitch.tv/docs/api/reference/#get-users) *&nbsp;* [?](https://github.com/run/1)',
        '- [ ] Legacy Item *&nbsp;* [?](https://github.com/run/2) *&nbsp;* [R](# "Removed 2026-02-01")',
        '- [ ] ItemX*&nbsp;* [?](https://github.com/run/3)',
        'Unexpected stray line',
        '# ',
    ].join('\n');

    const parsed = parseIssueBody(markdown, core);
    assert.deepEqual(parsed.header, ['Global tracking note']);
    assert.equal(parsed.data['Twitch API'].__etag, 'OLDHASH');
    assert.equal(parsed.data['Twitch API'].__date, '2026-01-01T00:00Z');
    assert.deepEqual(parsed.data['Twitch API'].__header, ['Section intro line']);
    assert.equal(parsed.data['Twitch API'].Users['Get Users'].checked, true);
    assert.equal(parsed.data['Twitch API'].Users['Legacy Item'].removalDate, '2026-02-01');
    assert.equal(parsed.data['Twitch API'].Users['ItemX'].checked, false);
    assert.equal(parsed.data['Twitch API'].Users['ItemX'].removalDate, null);
    assert.ok(core.logs.warning.some((line) => line.includes('non-conforming section header')));
    assert.ok(core.logs.warning.some((line) => line.includes('random line')));
});

test('applyDiffToIssueBody and renderIssueBody update checkboxes, removal badges, expiration, and forceIssue slugs', () => {
    const core = createFakeCore();
    const now = new Date('2026-03-15T12:00:00Z');
    const initialBody = parseIssueBody(
        [
            'Header',
            '',
            '# [Docs](https://example.com/docs/)',
            'ETag: OLD',
            'Date: 2026-02-01T00:00Z',
            '',
            '### Endpoints',
            '- [x] [Alpha](https://example.com/docs/#alpha) *&nbsp;* [?](https://github.com/run/1)',
            '- [x] [Beta](https://example.com/docs/#beta) *&nbsp;* [?](https://github.com/run/1)',
            '- [x] [Returned](https://example.com/docs/#returned) *&nbsp;* [?](https://github.com/run/1) *&nbsp;* [R](# "Removed 2026-03-10")',
            '- [x] [Expired](https://example.com/docs/#expired) *&nbsp;* [?](https://github.com/run/1) *&nbsp;* [R](# "Removed 2026-01-01")',
        ].join('\n'),
        core,
    );

    const applied = applyDiffToIssueBody({
        body: initialBody,
        docparser: { friendlyname: 'Docs', url: 'https://example.com/docs/' },
        diff: {
            endpoints: {
                Alpha: { _operation: 'modified' },
                Beta: { _operation: 'removed' },
                Returned: { _operation: 'added' },
                Gamma: { _operation: 'added' },
            },
        },
        newData: {
            toc: {
                Endpoints: [
                    { endpoint: 'Alpha' },
                    { endpoint: 'Returned' },
                    { endpoint: 'Gamma' },
                ],
            },
            endpoints: {
                Alpha: { slug: '#alpha-v2' },
                Returned: { slug: '#returned' },
                Gamma: { slug: '#gamma' },
            },
        },
        oldEtag: 'OLD',
        sha: 'NEWSHA',
        date: '2026-03-15T12:00Z',
        runUrl: 'https://github.com/run/99',
        forceIssue: false,
        now,
        core,
    });

    assert.equal(applied.hasChanges, true);
    const rendered = renderIssueBody(applied.body, { now, core });
    assert.equal(rendered.hasExpiredRemovals, true);
    assert.match(rendered.markdown, /ETag: NEWSHA/);
    assert.match(rendered.markdown, /- \[ \] \[Alpha\]\(https:\/\/example\.com\/docs\/#alpha-v2\) \*&nbsp;\* \[\?\]\(https:\/\/github\.com\/run\/99\)/);
    assert.match(rendered.markdown, /- \[ \] \[Beta\]\(https:\/\/example\.com\/docs\/#beta\) \*&nbsp;\* \[\?\]\(https:\/\/github\.com\/run\/99\) \*&nbsp;\* \[R\]\(# "Removed 2026-03-15"\)/);
    assert.match(rendered.markdown, /- \[ \] \[Gamma\]\(https:\/\/example\.com\/docs\/#gamma\) \*&nbsp;\* \[\?\]\(https:\/\/github\.com\/run\/99\)/);
    assert.match(rendered.markdown, /- \[ \] \[Returned\]\(https:\/\/example\.com\/docs\/#returned\) \*&nbsp;\* \[\?\]\(https:\/\/github\.com\/run\/99\)/);
    assert.doesNotMatch(rendered.markdown, /Expired/);

    const forceApplied = applyDiffToIssueBody({
        body: parseIssueBody(
            [
                '# [Docs](https://example.com/docs/)',
                'ETag: NEWSHA',
                '',
                '### Endpoints',
                '- [x] [Alpha](https://example.com/docs/#old-slug) *&nbsp;* [?](https://github.com/run/1)',
            ].join('\n'),
            core,
        ),
        docparser: { friendlyname: 'Docs', url: 'https://example.com/docs/' },
        diff: {},
        newData: {
            toc: { Endpoints: [{ endpoint: 'Alpha' }] },
            endpoints: { Alpha: { slug: '#new-slug' } },
        },
        oldEtag: 'NEWSHA',
        sha: 'NEWSHA',
        date: '2026-03-15T12:00Z',
        runUrl: 'https://github.com/run/100',
        forceIssue: true,
        now,
        core,
    });
    assert.equal(forceApplied.hasChanges, true);
    assert.equal(forceApplied.body.data.Docs.Endpoints.Alpha.url, 'https://example.com/docs/#new-slug');
});

test('cleanupOldCaches keeps newest cache and handles API error statuses', async () => {
    const core = createFakeCore();
    const deleted = [];
    const github = {
        rest: {
            actions: {
                async getActionsCacheList() {
                    return {
                        status: 200,
                        data: {
                            actions_caches: [
                                { id: 101, key: 'docparser-new' },
                                { id: 100, key: 'docparser-old-1' },
                                { id: 99, key: 'docparser-old-2' },
                            ],
                        },
                    };
                },
                async deleteActionsCacheById({ cache_id }) {
                    deleted.push(cache_id);
                    return { status: cache_id === 100 ? 204 : 500 };
                },
            },
        },
    };

    const result = await cleanupOldCaches({ github, context: createContext(), core });
    assert.equal(result.listed, true);
    assert.deepEqual(deleted, [100, 99]);
    assert.deepEqual(result.deletedIds, [100]);
    assert.ok(core.logs.warning.some((line) => line.includes('Failed to delete cache')));

    const listFailCore = createFakeCore();
    const failResult = await cleanupOldCaches({
        github: {
            rest: {
                actions: {
                    async getActionsCacheList() {
                        return { status: 403, data: {} };
                    },
                },
            },
        },
        context: createContext(),
        core: listFailCore,
    });
    assert.equal(failResult.listed, false);
    assert.ok(listFailCore.logs.warning.some((line) => line.includes('Failed to list caches')));
});

test('run reports DocParserFinder failure and missing output', async () => {
    const workDir = createTempWorkspace();
    try {
        const core = createFakeCore();
        const github = { rest: { actions: {}, issues: {} } };
        const execFail = {
            async getExecOutput() {
                return { exitCode: 1, stdout: '', stderr: 'finder boom' };
            },
        };

        const failResult = await run({ github, context: createContext(), core, exec: execFail, workDir });
        assert.equal(failResult.ok, false);
        assert.equal(failResult.error, 'docparser-finder-failed');
        assert.deepEqual(core.logs.failed, ['DocParserFinder encountered an error']);
        assert.ok(core.logs.error.includes('finder boom'));

        const missingCore = createFakeCore();
        const execMissing = {
            async getExecOutput() {
                return { exitCode: 0, stdout: '', stderr: '' };
            },
        };
        const missingResult = await run({ github, context: createContext(), core: missingCore, exec: execMissing, workDir });
        assert.equal(missingResult.ok, false);
        assert.equal(missingResult.error, 'docparser-finder-missing-output');
        assert.deepEqual(missingCore.logs.failed, ['DocParserFinder failed']);
    } finally {
        fs.rmSync(workDir, { recursive: true, force: true });
    }
});

test('run executes deduplicated diff flow, handles parser failure, and preserves ETag on failed issue update', async () => {
    const workDir = createTempWorkspace();
    try {
        const parserDir = path.join(workDir, 'DocParser', 'parsers', 'sample');
        const cacheDir = path.join(workDir, '.cache');
        const outputDir = path.join(workDir, '.output');
        fs.mkdirSync(parserDir, { recursive: true });
        fs.mkdirSync(cacheDir, { recursive: true });
        fs.mkdirSync(outputDir, { recursive: true });
        fs.writeFileSync(path.join(parserDir, 'ok.py'), '# ok', 'utf8');
        fs.writeFileSync(path.join(parserDir, 'broken.py'), '# broken', 'utf8');

        const encodedOk = encodeURIComponent('Sample API');
        const encodedRetry = encodeURIComponent('Retry API');
        fs.writeFileSync(path.join(cacheDir, `${encodedOk}.json`), '{}', 'utf8');
        fs.writeFileSync(path.join(cacheDir, `${encodedRetry}.json`), '{}', 'utf8');
        fs.writeFileSync(
            path.join(cacheDir, 'latest_etags.json'),
            JSON.stringify({ 'Sample API': { 7: 'PREV' }, 'Retry API': { 8: 'PREV8' } }),
            'utf8',
        );

        const issueUpdates = [];
        const github = {
            rest: {
                issues: {
                    async get({ issue_number }) {
                        return {
                            status: 200,
                            data: {
                                body:
                                    issue_number === 7
                                        ? '# [Sample API](https://example.com/)\nETag: PREV\n\n### Core\n- [x] [Get Item](https://example.com/#get-item)'
                                        : '# [Retry API](https://example.com/)\nETag: PREV8\n\n### Core\n- [x] [Get Other](https://example.com/#get-other)',
                            },
                        };
                    },
                    async update(payload) {
                        issueUpdates.push(payload);
                        return { status: payload.issue_number === 7 ? 200 : 500 };
                    },
                },
                actions: {
                    async getActionsCacheList() {
                        return { status: 200, data: { actions_caches: [{ id: 1, key: 'docparser-1' }] } };
                    },
                },
            },
        };

        const exec = {
            async getExecOutput(_cmd, args) {
                if (args.includes('./DocParser/DocParserFinder.py')) {
                    fs.writeFileSync(
                        path.join(outputDir, 'docparsers.json'),
                        JSON.stringify({
                            'a.cs': [
                                { friendlyname: 'Sample API', issue: 7, url: 'https://example.com/', parser: 'sample/ok' },
                                { friendlyname: 'Sample API', issue: 7, url: 'https://example.com/', parser: 'sample/ok' },
                                { friendlyname: 'Bad Path', issue: 9, url: 'https://example.com/', parser: '../bad' },
                                { friendlyname: 'Broken API', issue: 10, url: 'https://example.com/', parser: 'sample/broken' },
                                { friendlyname: 'Retry API', issue: 8, url: 'https://example.com/', parser: 'sample/ok' },
                            ],
                        }),
                        'utf8',
                    );
                    return { exitCode: 0, stdout: '', stderr: '' };
                }

                if (args.includes('./DocParser/parsers/sample/broken.py')) {
                    const outIdx = args.indexOf('--out');
                    const outFile = args[outIdx + 1].replace('./.output/', '');
                    fs.writeFileSync(path.join(outputDir, `${outFile}.stderr.txt`), 'parser detail stderr', 'utf8');
                    return { exitCode: 2, stdout: '', stderr: 'parser crashed' };
                }

                const outIdx = args.indexOf('--out');
                const outFile = args[outIdx + 1].replace('./.output/', '');
                const diffIdx = args.indexOf('--diffout');
                const diffFile = args[diffIdx + 1].replace('./.output/', '');
                const isRetry = outFile.startsWith(encodedRetry);
                const endpointName = isRetry ? 'Get Other' : 'Get Item';
                const slug = isRetry ? '#get-other-v2' : '#get-item-v2';

                fs.writeFileSync(
                    path.join(outputDir, outFile),
                    JSON.stringify({
                        toc: { Core: [{ endpoint: endpointName }] },
                        endpoints: { [endpointName]: { slug } },
                    }),
                    'utf8',
                );
                fs.writeFileSync(
                    path.join(outputDir, diffFile),
                    JSON.stringify({
                        endpoints: { [endpointName]: { _operation: 'modified' } },
                    }),
                    'utf8',
                );
                return { exitCode: 0, stdout: '', stderr: '' };
            },
        };

        const core = createFakeCore();
        const result = await run({
            github,
            context: createContext(),
            core,
            exec,
            workDir,
            now: () => new Date('2026-05-01T10:20:30Z'),
        });

        assert.equal(result.ok, true);
        assert.equal(result.processed, 1);
        assert.equal(result.updated, 1);
        assert.equal(result.skipped, 2);
        assert.equal(result.failed, 2);
        assert.equal(issueUpdates.length, 2);
        assert.match(issueUpdates[0].body, /- \[ \] \[Get Item\]\(https:\/\/example\.com\/#get-item-v2\)/);
        assert.ok(core.logs.error.includes('parser detail stderr'));
        assert.ok(fs.existsSync(path.join(workDir, '.diff', `${encodedOk}.diff.json`)));

        const savedEtags = JSON.parse(fs.readFileSync(path.join(cacheDir, 'latest_etags.json'), 'utf8'));
        assert.notEqual(savedEtags['Sample API'][7], 'PREV');
        assert.equal(savedEtags['Retry API'][8], 'PREV8');
    } finally {
        fs.rmSync(workDir, { recursive: true, force: true });
    }
});
