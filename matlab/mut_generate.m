function rows = mut_generate(job, libName, workDir)
%MUT_GENERATE Generate MC/DC test cases with Simulink Design Verifier.
% rows: case, u, obj, cov and warn result rows.

rows = {};
local_progress(job.progFile, 'harness');
h = mut_harness(job, libName, workDir);

opts = sldvoptions;
opts.Mode = 'TestGeneration';
opts.ModelCoverageObjectives = 'MCDC';
opts.MaxProcessTime = job.maxtime;
opts.OutputDir = fullfile(workDir, 'sldv');
opts.SaveHarnessModel = 'off';
opts.SaveReport = 'off';
try
    opts.SaveDataFile = 'on';  % R2015a: confirm the option exists
catch
    % newer releases always save the data file
end

local_progress(job.progFile, 'design verifier');
[status, files, msg] = sldvrun(h.mdl, opts, false);
if ~isstruct(files) || ~isfield(files, 'DataFile') || isempty(files.DataFile) ...
        || exist(files.DataFile, 'file') ~= 2
    error('mut:sldv', ['Design Verifier produced no result (status %d). The block may be ' ...
        'incompatible. %s'], status, local_msg(msg));
end
if status ~= 1
    rows{end+1, 1} = {'warn', sprintf('Design Verifier status %d (-1 = time limit). %s', ...
        status, local_msg(msg))};
end
loaded = load(files.DataFile);
if ~isfield(loaded, 'sldvData')
    error('mut:sldv', 'No sldvData in %s', files.DataFile);
end
data = loaded.sldvData;

% ----- test cases -----
ncase = 0;
if isfield(data, 'TestCases')
    ncase = numel(data.TestCases);
end
if ncase == 0
    rows{end+1, 1} = {'warn', 'Design Verifier returned no test cases.'};
end
for c = 1:ncase
    tc = data.TestCases(c);
    t = double(tc.timeValues(:))';
    if isempty(t)
        error('mut:sldv', 'Test case %d has no time values.', c);
    end
    dv = tc.dataValues;
    if ~iscell(dv)
        dv = {dv};
    end
    if numel(dv) ~= numel(h.inNum)
        error('mut:sldv', 'Test case %d has %d signals, harness has %d inputs.', ...
            c, numel(dv), numel(h.inNum));
    end
    n = round(t(end) / job.ts) + 1;
    % zero-order hold onto the grid; timeValues may be unevenly spaced
    idx = zeros(1, n);
    j = 1;
    for k = 1:n
        now_ = (k - 1) * job.ts + job.ts * 1e-6;
        while j < numel(t) && t(j+1) <= now_
            j = j + 1;
        end
        idx(k) = j;
    end
    rows{end+1, 1} = {'case', sprintf('%d', c), sprintf('%d', n)}; %#ok<AGROW>
    for p = 1:numel(dv)
        v = dv{p};
        if iscell(v) || numel(v) ~= numel(t)
            error('mut:sldv', 'Test case %d signal %d is not a scalar time series.', c, p);
        end
        v = double(v(:))';
        rows{end+1, 1} = {'u', sprintf('%d', c), sprintf('%d', h.inNum(p)), ...
            strtrim(sprintf('%.17g ', v(idx)))}; %#ok<AGROW>
    end
end

% ----- objectives -----
types = {'Decision', 'Condition', 'MCDC'};
done = [0 0 0];
total = [0 0 0];
for i = 1:numel(data.Objectives)
    ob = data.Objectives(i);
    k = find(strcmpi(ob.type, types), 1);
    if isempty(k)
        continue
    end
    st = local_state(ob.status);
    blockPath = '';
    if isfield(ob, 'modelObjectIdx') && ~isempty(ob.modelObjectIdx)
        mo = data.ModelObjects(ob.modelObjectIdx(1));
        if isfield(mo, 'slPath')
            blockPath = mo.slPath;
        elseif isfield(mo, 'descr')
            blockPath = mo.descr;
        end
    end
    blockPath = local_map_path(blockPath, h.mdl, job.block);
    total(k) = total(k) + 1;
    done(k) = done(k) + strcmp(st, 'satisfied');
    rows{end+1, 1} = {'obj', types{k}, blockPath, ob.descr, ...
        sprintf('%d', strcmp(st, 'satisfied')), st}; %#ok<AGROW>
end
for k = 1:3
    rows{end+1, 1} = {'cov', types{k}, sprintf('%d', done(k)), sprintf('%d', total(k))}; %#ok<AGROW>
end
end

function st = local_state(s)
% R2015a: confirm the exact status strings. Matched loosely on purpose.
s = lower(s);
if ~isempty(strfind(s, 'unsatisf'))
    st = 'unsatisfiable';
elseif ~isempty(strfind(s, 'undecided'))
    st = 'undecided';
elseif ~isempty(strfind(s, 'error'))
    st = 'error';
elseif ~isempty(strfind(s, 'satisfied'))
    st = 'satisfied';
else
    st = 'undecided';
end
end

function p = local_map_path(p, mdl, block)
% Replace the harness prefix with the original block path.
prefix = {[mdl '/SUT'], 'SUT'};
for i = 1:numel(prefix)
    n = numel(prefix{i});
    if strcmp(p, prefix{i}) || strncmp(p, [prefix{i} '/'], n + 1)
        p = [block p(n+1:end)];
        return
    end
end
end

function s = local_msg(msg)
s = '';
try
    for i = 1:numel(msg)
        s = [s ' ' msg(i).msg]; %#ok<AGROW>
    end
catch
    if ischar(msg)
        s = msg;
    end
end
end

function local_progress(file, msg)
fid = fopen(file, 'a', 'n', 'UTF-8');
if fid >= 0
    fprintf(fid, '%s\n', msg);
    fclose(fid);
end
end
