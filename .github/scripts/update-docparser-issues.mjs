import { createHash } from 'node:crypto';
import * as nodeFs from 'node:fs';
import * as nodePath from 'node:path';

export const ISSUE_PATTERN =
    /(\[(?<Check>[ xX])\] )?(\[)?(?<Name>[^\[\]]+)(\])?(\((?<URL>[^\(\)]*)\))?( \*&nbsp;\* )?(\[\?\]\((?<WORKFLOW>[^\(\)]*)\))?( \*&nbsp;\* )?(\[R\]\(# "Removed (?<REMOVALDATE>[^\(\)"]*)"\))?/;

export const REMOVAL_TIME_LIMIT_DAYS = 30;
export const REMOVAL_TIME_LIMIT_MS = 1000 * 60 * 60 * 24 * REMOVAL_TIME_LIMIT_DAYS;

const METADATA_KEYS = new Set(['__header', '__url', '__etag', '__date']);
const PARSER_NAME_PATTERN = /^[a-zA-Z0-9_-]+(?:\/[a-zA-Z0-9_-]+)*$/;
const NBSP_SEPARATOR = '*&nbsp;*';

function isMetadataKey(key) {
    return METADATA_KEYS.has(key);
}

/**
 * Validates that a DocParser module path stays strictly within the parsers root directory.
 */
export function isValidParserPath(parser, parsersRoot, pathModule = nodePath) {
    if (typeof parser !== 'string' || !PARSER_NAME_PATTERN.test(parser)) {
        return { valid: false, reason: 'invalid-name', resolvedPath: null };
    }

    const root = pathModule.resolve(parsersRoot);
    const resolvedPath = pathModule.resolve(root, `${parser}.py`);
    if (!resolvedPath.startsWith(`${root}${pathModule.sep}`)) {
        return { valid: false, reason: 'escapes-root', resolvedPath: null };
    }

    return { valid: true, reason: null, resolvedPath };
}

/**
 * Returns whether the current workflow invocation requests a forced issue update.
 */
export function isForceIssue(context) {
    if (context?.eventName !== 'workflow_dispatch') {
        return false;
    }

    const raw = context?.payload?.inputs?.forceIssue;
    if (raw === true) {
        return true;
    }

    return typeof raw === 'string' && raw.trim().toLowerCase() === 'true';
}

/**
 * Formats a Date into UTC minute-precision ISO-8601 format (YYYY-MM-DDTHH:mmZ).
 */
export function formatUtcMinuteTimestamp(date = new Date()) {
    const iso = date.toISOString();
    return `${iso.substring(0, iso.lastIndexOf(':'))}${iso.substring(iso.length - 1)}`;
}

/**
 * Computes an uppercase hexadecimal SHA-256 digest of a Buffer or UTF-8 string.
 */
export function computeSha256Hex(content) {
    return createHash('sha256').update(content).digest('hex').toUpperCase();
}

/**
 * Loads the ETag cache JSON file, returning an empty object when missing or invalid.
 */
export function loadLatestEtags(fsModule, cachePath, core) {
    try {
        fsModule.accessSync(cachePath);
    } catch {
        core.info('No existing etags found');
        return {};
    }

    core.info('Loading latest etags...');
    try {
        const parsed = JSON.parse(fsModule.readFileSync(cachePath, 'utf8'));
        if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
            core.warning('Existing latest_etags.json is not an object, resetting cache...');
            return {};
        }

        core.debug(`latestEtags: ${JSON.stringify(parsed)}`);
        return parsed;
    } catch (error) {
        core.warning(`Failed to parse latest_etags.json, resetting cache: ${error.message}`);
        return {};
    }
}

/**
 * Writes the ETag cache JSON file to disk.
 */
export function saveLatestEtags(fsModule, cachePath, latestEtags, core) {
    core.info('Saving latest etags...');
    fsModule.writeFileSync(cachePath, JSON.stringify(latestEtags), 'utf8');
}

/**
 * Parses an existing tracking issue body into structured headers, sections, categories, and items.
 */
export function parseIssueBody(issueBody, core) {
    const body = {
        header: [],
        data: {},
    };

    core.debug('Start parsing issue');
    let section = '__HEADER';
    let category = '__header';

    for (const rawLine of (issueBody ?? '').split('\n')) {
        const line = rawLine.replace(/\r$/, '');
        core.debug(`Line: ${line}`);

        if (line.startsWith('# ')) {
            core.debug('H1');
            ISSUE_PATTERN.lastIndex = 0;
            const match = ISSUE_PATTERN.exec(line.substring(2));
            if (match === null) {
                core.warning('Found non-conforming section header, skipping...');
                core.debug(line);
                continue;
            }

            section = match.groups.Name;
            const url = match.groups.URL;
            core.debug(`--Section: ${section} <> URL: ${url}`);
            if (!Object.hasOwn(body.data, section)) {
                core.debug('--Add section');
                body.data[section] = {
                    __header: [],
                    __url: url,
                    __etag: '',
                    __date: '',
                };
            }

            category = '__header';
        } else if (line.startsWith('ETag: ') && section !== '__HEADER' && category === '__header') {
            core.debug('--ETag');
            body.data[section].__etag = line.substring(6);
        } else if (line.startsWith('Date: ') && section !== '__HEADER' && category === '__header') {
            core.debug('--Date');
            body.data[section].__date = line.substring(6);
        } else if (line.startsWith('### ') && section !== '__HEADER') {
            core.debug('--H3');
            category = line.substring(4);
            core.debug(`----Category: ${category}`);
            if (!Object.hasOwn(body.data[section], category)) {
                core.debug('----Add Category');
                body.data[section][category] = {};
            }
        } else if (line.startsWith('- ') && section !== '__HEADER' && category !== '__header') {
            core.debug('----LI');
            ISSUE_PATTERN.lastIndex = 0;
            const match = ISSUE_PATTERN.exec(line.substring(2));
            if (match === null) {
                core.warning('Found non-conforming item, skipping...');
                core.debug(line);
                continue;
            }

            const check = match.groups.Check ?? '';
            let name = match.groups.Name;
            const url = match.groups.URL;
            const workflow = match.groups.WORKFLOW;
            const removalDate = match.groups.REMOVALDATE;

            const trimmedName = name.trimEnd();
            if (trimmedName.endsWith(NBSP_SEPARATOR)) {
                name = trimmedName.slice(0, -NBSP_SEPARATOR.length).trimEnd();
            }

            core.debug(`------Checked: ${check} <> Name: ${name} <> URL: ${url} <> WORKFLOW: ${workflow} <> Removal Date: ${removalDate}`);
            if (!Object.hasOwn(body.data[section][category], name)) {
                core.debug('------Add item');
                body.data[section][category][name] = {};
            }

            body.data[section][category][name].checked = check.toLowerCase() === 'x';
            body.data[section][category][name].url = url;
            body.data[section][category][name].workflow = workflow;
            body.data[section][category][name].removalDate =
                removalDate === undefined || removalDate === 'undefined' ? null : removalDate;
        } else if (section !== '__HEADER' && category === '__header') {
            if (line.trim().length > 0) {
                core.debug('--Header line');
                body.data[section].__header.push(line);
            }
        } else if (section === '__HEADER') {
            if (line.trim().length > 0) {
                core.debug('-Global Header Line');
                body.header.push(line);
            }
        } else if (line.trim().length > 0) {
            core.warning('Found random line, skipping...');
            core.debug(line);
        }
    }

    return body;
}

/**
 * Applies parsed DocParser diff results and TOC entries onto the structured issue body.
 */
export function applyDiffToIssueBody({
    body,
    docparser,
    diff,
    newData,
    oldEtag,
    sha,
    date,
    runUrl,
    forceIssue = false,
    now = new Date(),
    core,
}) {
    let hasChanges = false;
    const section = docparser.friendlyname;
    core.debug(`Section ${section}`);

    if (!Object.hasOwn(body.data, section)) {
        core.debug('--Add section');
        body.data[section] = {
            __header: [],
            __url: docparser.url,
            __etag: '',
            __date: '',
        };
        hasChanges = true;
    }

    const diffEndpoints = Object.hasOwn(diff, 'endpoints') && diff.endpoints !== null && typeof diff.endpoints === 'object'
        ? diff.endpoints
        : {};
    const diffKeys = Object.keys(diffEndpoints);
    const toc = newData.toc ?? {};
    const newEndpoints = newData.endpoints ?? {};

    if (diffKeys.length > 0 || oldEtag === '') {
        hasChanges = true;
        if (diffKeys.length > 0) {
            core.debug(`Found ${diffKeys.length} keys`);
        } else {
            core.debug('No keys found, but oldEtag is empty');
        }

        body.data[section].__etag = sha;
        body.data[section].__date = date;

        for (const category of Object.keys(toc)) {
            core.debug(`Category ${category}`);
            if (!Object.hasOwn(body.data[section], category)) {
                core.debug('--Add category');
                body.data[section][category] = {};
            }

            for (const endpoint of toc[category]) {
                core.debug(`Endpoint ${endpoint.endpoint}`);
                if (!Object.hasOwn(body.data[section][category], endpoint.endpoint)) {
                    core.debug('--Add endpoint');
                    body.data[section][category][endpoint.endpoint] = {
                        checked: false,
                        url: '',
                        workflow: runUrl,
                        removalDate: null,
                    };
                }
            }
        }

        for (const endpoint of diffKeys) {
            core.debug(`Endpoint ${endpoint}`);
            const endpointDiff = diffEndpoints[endpoint];
            const operation =
                endpointDiff !== null &&
                typeof endpointDiff === 'object' &&
                Object.hasOwn(endpointDiff, '_operation') &&
                endpointDiff._operation !== 'none'
                    ? endpointDiff._operation
                    : 'changed';

            for (const category of Object.keys(body.data[section])) {
                if (isMetadataKey(category)) {
                    continue;
                }

                core.debug(`--Check category ${category}`);
                if (!Object.hasOwn(body.data[section][category], endpoint)) {
                    continue;
                }

                core.debug('----Found in body');
                core.info(`${endpoint}: ${operation}`);
                const item = body.data[section][category][endpoint];
                item.checked = false;
                item.workflow = runUrl;

                if (Object.hasOwn(newEndpoints, endpoint)) {
                    core.debug('----Found in newData');
                    if (newEndpoints[endpoint].slug !== undefined && newEndpoints[endpoint].slug !== null) {
                        core.debug('------Has slug');
                        item.url = new URL(newEndpoints[endpoint].slug, docparser.url).toString();
                    }

                    if (item.removalDate !== null && item.removalDate !== undefined) {
                        core.debug('------Was removed, but is now back');
                        item.removalDate = null;
                    }
                } else {
                    core.debug('----Was removed');
                    if (item.removalDate === null || item.removalDate === undefined) {
                        item.removalDate = now.toISOString().slice(0, 10);
                    }
                }
            }
        }
    }

    if (forceIssue) {
        core.debug('Slug update');
        for (const category of Object.keys(body.data[section])) {
            if (isMetadataKey(category)) {
                continue;
            }

            core.debug(`--Check category ${category}`);
            for (const endpoint of Object.keys(body.data[section][category])) {
                core.debug(`----Check Endpoint ${endpoint}`);
                if (
                    Object.hasOwn(newEndpoints, endpoint) &&
                    newEndpoints[endpoint].slug !== undefined &&
                    newEndpoints[endpoint].slug !== null
                ) {
                    const newUrl = new URL(newEndpoints[endpoint].slug, docparser.url).toString();
                    if (body.data[section][category][endpoint].url !== newUrl) {
                        hasChanges = true;
                        core.debug('--------Url changed, updating...');
                        body.data[section][category][endpoint].url = newUrl;
                    }
                }
            }
        }
    }

    return { body, hasChanges };
}

/**
 * Renders the structured issue body back into Markdown, pruning entries past the removal retention limit.
 */
export function renderIssueBody(body, { now = new Date(), removalTimeLimitMs = REMOVAL_TIME_LIMIT_MS, core }) {
    let hasExpiredRemovals = false;
    const removalTimeLimitDays = removalTimeLimitMs / (1000 * 60 * 60 * 24);
    const lines = [];

    core.debug('--Global header');
    for (const line of body.header) {
        lines.push(line);
    }

    for (const section of Object.keys(body.data)) {
        core.debug(`--Section ${section}`);
        const sdata = body.data[section];
        core.debug(`----URL: ${sdata.__url}`);
        lines.push('');
        lines.push(`# [${section}](${sdata.__url})`);

        if (sdata.__etag.length > 0) {
            core.debug('----ETag');
            lines.push(`ETag: ${sdata.__etag}`);
        }

        if (sdata.__date.length > 0) {
            core.debug('----Date');
            lines.push(`Date: ${sdata.__date}`);
        }

        if (sdata.__header.length > 0) {
            core.debug('----Header');
            for (const line of sdata.__header) {
                lines.push(line);
            }
        }

        for (const category of Object.keys(sdata)) {
            if (isMetadataKey(category)) {
                continue;
            }

            core.debug(`----Category ${category}`);
            const cdata = sdata[category];
            const ckeys = Object.keys(cdata);
            if (ckeys.length === 0) {
                continue;
            }

            ckeys.sort();
            lines.push('');
            lines.push(`### ${category}`);

            for (const item of ckeys) {
                core.debug(`------Item ${item}`);
                const idata = cdata[item];
                core.debug(`--------Checked: ${idata.checked ? 'x' : ' '} <> URL: ${idata.url} <> Removal Date: ${idata.removalDate}`);

                if (idata.removalDate !== null && idata.removalDate !== undefined) {
                    const removalDate = new Date(idata.removalDate);
                    if (now - removalDate > removalTimeLimitMs) {
                        hasExpiredRemovals = true;
                        core.debug(`--------Item removed more than ${removalTimeLimitDays} days ago, skipping...`);
                        continue;
                    }
                }

                const hasNoUrl = idata.url === undefined || idata.url === null || idata.url.trim().length === 0;
                const checkMark = idata.checked ? 'x' : ' ';
                const label = hasNoUrl ? item : `[${item}](${idata.url})`;
                const workflowPart =
                    idata.workflow !== undefined && idata.workflow !== null ? ` *&nbsp;* [?](${idata.workflow})` : '';
                const removalPart =
                    idata.removalDate !== undefined && idata.removalDate !== null
                        ? ` *&nbsp;* [R](# "Removed ${idata.removalDate}")`
                        : '';

                lines.push(`- [${checkMark}] ${label}${workflowPart}${removalPart}`);
            }

            lines.push('');
        }
    }

    return {
        markdown: lines.join('\n'),
        hasExpiredRemovals,
    };
}

/**
 * Keeps the most recent DocParser Actions cache and deletes older matching entries.
 */
export async function cleanupOldCaches({ github, context, core }) {
    core.info('Cleaning up old caches...');
    const { status: cacheStatus, data: caches } = await github.rest.actions.getActionsCacheList({
        owner: context.repo.owner,
        repo: context.repo.repo,
        key: 'docparser',
        ref: 'refs/heads/main',
        sort: 'created_at',
        direction: 'desc',
    });

    if (cacheStatus !== 200) {
        core.warning(`Failed to list caches...${cacheStatus}`);
        return { listed: false, deletedIds: [] };
    }

    const deletedIds = [];
    let first = true;
    core.startGroup('Cache Cleanup');
    try {
        for (const cache of caches.actions_caches) {
            if (first) {
                core.info(`Keeping cache ${cache.key} (${cache.id})`);
                first = false;
                continue;
            }

            const { status: deleteStatus } = await github.rest.actions.deleteActionsCacheById({
                owner: context.repo.owner,
                repo: context.repo.repo,
                cache_id: cache.id,
            });

            if (deleteStatus !== 204) {
                core.warning(`Failed to delete cache ${cache.key} (${cache.id})...${deleteStatus}`);
            } else {
                core.info(`Deleted cache ${cache.key} (${cache.id})`);
                deletedIds.push(cache.id);
            }
        }
    } finally {
        core.endGroup();
    }

    return { listed: true, deletedIds };
}

/**
 * Discovers DocParsers, executes diffs against cached outputs, updates GitHub tracking issues, and prunes old caches.
 */
export async function run({
    github,
    context,
    core,
    exec,
    fs = nodeFs,
    path = nodePath,
    workDir = '.',
    now = () => new Date(),
}) {
    core.info('Preparing...');

    const cacheDir = path.join(workDir, '.cache');
    const diffDir = path.join(workDir, '.diff');
    const outputDir = path.join(workDir, '.output');
    const etagsPath = path.join(cacheDir, 'latest_etags.json');
    const docparsersPath = path.join(outputDir, 'docparsers.json');
    const parsersRoot = path.resolve(workDir, 'DocParser', 'parsers');

    const repoInfo = `${context.repo.owner}/${context.repo.repo}`;
    const runUrl = `${context.serverUrl}/${repoInfo}/actions/runs/${context.runId}`;
    const forceIssue = isForceIssue(context);

    fs.mkdirSync(cacheDir, { recursive: true });
    fs.mkdirSync(diffDir, { recursive: true });
    fs.mkdirSync(outputDir, { recursive: true });

    const latestEtags = loadLatestEtags(fs, etagsPath, core);

    core.info('Finding DocParsers...');
    const finderResult = await exec.getExecOutput(
        'uv',
        ['run', '--project', './DocParser', './DocParser/DocParserFinder.py', '--folder', '.', '--out', './.output/docparsers.json'],
        { ignoreReturnCode: true },
    );

    if (finderResult.exitCode !== 0) {
        core.error('Encountered an error running DocParserFinder, exiting...');
        core.error(finderResult.stderr);
        core.setFailed('DocParserFinder encountered an error');
        return { ok: false, error: 'docparser-finder-failed', processed: 0, updated: 0, skipped: 0, failed: 1 };
    }

    try {
        fs.accessSync(docparsersPath);
    } catch {
        core.error('DocParserFinder failed');
        core.setFailed('DocParserFinder failed');
        return { ok: false, error: 'docparser-finder-missing-output', processed: 0, updated: 0, skipped: 0, failed: 1 };
    }

    const docparsers = JSON.parse(fs.readFileSync(docparsersPath, 'utf8'));
    core.info(`Found ${Object.keys(docparsers).length} DocParsers`);

    const seenDocParsers = new Set();
    let processed = 0;
    let updated = 0;
    let skipped = 0;
    let failed = 0;

    for (const file of Object.keys(docparsers)) {
        for (const docparser of docparsers[file]) {
            const docparserKey = JSON.stringify([
                docparser.friendlyname,
                docparser.issue,
                docparser.url,
                docparser.parser,
            ]);

            if (seenDocParsers.has(docparserKey)) {
                core.info(`Skipping duplicate DocParser ${docparser.friendlyname} (issue ${docparser.issue}) from ${file}...`);
                skipped++;
                continue;
            }

            seenDocParsers.add(docparserKey);
            core.startGroup(docparser.friendlyname);
            try {
                const name = encodeURIComponent(docparser.friendlyname);
                const parserValidation = isValidParserPath(docparser.parser, parsersRoot, path);
                if (!parserValidation.valid) {
                    const message =
                        parserValidation.reason === 'escapes-root'
                            ? `Parser path escapes parsers directory: ${docparser.parser}, skipping...`
                            : `Invalid parser path ${docparser.parser}, skipping...`;
                    core.warning(message);
                    skipped++;
                    continue;
                }

                try {
                    fs.accessSync(parserValidation.resolvedPath);
                    core.debug('Found parser');
                } catch {
                    core.warning(`Parser ${docparser.parser} not found, skipping...`);
                    skipped++;
                    continue;
                }

                const outputJsonPath = path.join(outputDir, `${name}.json`);
                const outputDiffPath = path.join(outputDir, `${name}.diff.json`);
                const cacheJsonPath = path.join(cacheDir, `${name}.json`);
                const targetDiffPath = path.join(diffDir, `${name}.diff.json`);

                let parameters = [
                    'run',
                    '--project',
                    './DocParser',
                    `./DocParser/parsers/${docparser.parser}.py`,
                    '--url',
                    docparser.url,
                    '--out',
                    `./.output/${name}.json`,
                ];
                let shouldDiff = false;
                try {
                    fs.accessSync(cacheJsonPath);
                    core.debug('Found base file');
                    parameters = parameters.concat(['--lhs', `./.cache/${name}.json`, '--diffout', `./.output/${name}.diff.json`]);
                    shouldDiff = true;
                } catch {
                    core.warning('Base file not found, will not diff');
                }

                core.info(`Running parser ${docparser.parser}...`);
                const parserResult = await exec.getExecOutput('uv', parameters, { ignoreReturnCode: true });
                if (parserResult.exitCode !== 0) {
                    core.error('Encountered an error running the parser, skipping...');
                    core.error(parameters.join(' '));
                    core.error(parserResult.stderr);
                    const stderrLogPath = `${outputJsonPath}.stderr.txt`;
                    try {
                        fs.accessSync(stderrLogPath);
                        core.error(fs.readFileSync(stderrLogPath, 'utf8'));
                    } catch {
                        // Parser may not have written a stderr file.
                    }

                    failed++;
                    continue;
                }

                const sha = computeSha256Hex(fs.readFileSync(outputJsonPath));
                const currentTime = now();
                const date = formatUtcMinuteTimestamp(currentTime);
                core.debug(sha);
                core.debug(date);

                if (!Object.hasOwn(latestEtags, docparser.friendlyname)) {
                    latestEtags[docparser.friendlyname] = {};
                }

                if (!Object.hasOwn(latestEtags[docparser.friendlyname], docparser.issue)) {
                    latestEtags[docparser.friendlyname][docparser.issue] = '';
                }

                const oldEtag = latestEtags[docparser.friendlyname][docparser.issue];
                core.debug(`Old ETag (${docparser.friendlyname}/${docparser.issue}): ${oldEtag}`);

                if (shouldDiff) {
                    core.debug('Diffing');
                    const diff = JSON.parse(fs.readFileSync(outputDiffPath, 'utf8'));
                    const newData = JSON.parse(fs.readFileSync(outputJsonPath, 'utf8'));

                    if (Object.keys(diff).length === 0 && oldEtag !== '' && !forceIssue) {
                        core.info('No diff found, skipping issue update...');
                        skipped++;
                    } else if (Object.keys(newData).length === 0) {
                        core.info('No data found, skipping issue update...');
                        skipped++;
                    } else {
                        core.info(`Downloading issue ${docparser.issue}...`);
                        const { status: issueStatus, data: issue } = await github.rest.issues.get({
                            owner: context.repo.owner,
                            repo: context.repo.repo,
                            issue_number: docparser.issue,
                        });

                        if (issueStatus !== 200) {
                            core.warning(`Issue ${docparser.issue} not found, skipping...${issueStatus}`);
                            failed++;
                            continue;
                        }

                        const parsedBody = parseIssueBody(issue.body, core);
                        core.debug(`body: ${JSON.stringify(parsedBody)}`);
                        core.debug(`diff: ${JSON.stringify(diff)}`);
                        core.debug(`newData: ${JSON.stringify(newData)}`);

                        const applied = applyDiffToIssueBody({
                            body: parsedBody,
                            docparser,
                            diff,
                            newData,
                            oldEtag,
                            sha,
                            date,
                            runUrl,
                            forceIssue,
                            now: currentTime,
                            core,
                        });

                        const rendered = renderIssueBody(applied.body, { now: currentTime, core });
                        const hasChanges = applied.hasChanges || rendered.hasExpiredRemovals;

                        if (hasChanges) {
                            core.info('Updating issue...');
                            const { status: updateStatus } = await github.rest.issues.update({
                                owner: context.repo.owner,
                                repo: context.repo.repo,
                                issue_number: docparser.issue,
                                state: 'open',
                                status: 'In progress',
                                state_reason: 'reopened',
                                body: rendered.markdown,
                            });

                            if (updateStatus !== 200) {
                                core.warning(`Failed to update issue ${docparser.issue}, skipping...${updateStatus}`);
                                failed++;
                                continue;
                            }

                            latestEtags[docparser.friendlyname][docparser.issue] = sha;
                            updated++;
                        }
                    }
                }

                core.info('Updating base file...');
                fs.renameSync(outputJsonPath, cacheJsonPath);
                try {
                    fs.renameSync(outputDiffPath, targetDiffPath);
                } catch {
                    core.debug('No diff file to move');
                }

                processed++;
            } finally {
                core.endGroup();
            }
        }
    }

    saveLatestEtags(fs, etagsPath, latestEtags, core);
    await cleanupOldCaches({ github, context, core });

    return { ok: true, processed, updated, skipped, failed };
}
