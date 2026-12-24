function rows = mut_run(job, libName, workDir)
%MUT_RUN Simulate the test cases and collect outputs and coverage.
% rows: y, obj, cov, html and warn result rows.

rows = {};
if isempty(job.cases)
    error('mut:job', 'No test cases in job.');
end
local_progress(job.progFile, 'harness');
h = mut_harness(job, libName, workDir);
mdl = h.mdl;

if job.cov
    cvt = cvtest(h.sut);
    cvt.settings.decision = 1;
    cvt.settings.condition = 1;
    cvt.settings.mcdc = 1;
end
if ~isempty(h.inNum)
    set_param(mdl, 'LoadExternalInput', 'on', 'ExternalInput', 'mut_ext');
end

total = [];
for c = 1:numel(job.cases)
    no = job.cases(c).no;
    n = job.cases(c).n;
    if ~(n >= 1) || n ~= round(n)
        error('mut:job', 'Case %g: bad step count.', no);
    end
    local_progress(job.progFile, sprintf('case %d (%d/%d)', no, c, numel(job.cases)));

    if ~isempty(h.inNum)
        % Empty time vector: one row per step (documented form for discrete inputs).
        ext = struct('time', [], 'signals', []);
        for p = 1:numel(h.inNum)
            k = find([job.u.no] == no & [job.u.in] == h.inNum(p), 1, 'last');
            if isempty(k)
                error('mut:job', 'Case %d: no values for input %d.', no, h.inNum(p));
            end
            v = job.u(k).values(:);
            if numel(v) ~= n
                error('mut:job', 'Case %d input %d: %d values for %d steps.', ...
                    no, h.inNum(p), numel(v), n);
            end
            sig = struct('values', local_cast(v, h.inType{p}), 'dimensions', 1);
            if p == 1
                ext.signals = sig;
            else
                ext.signals(p) = sig;
            end
        end
        assignin('base', 'mut_ext', ext);
    end
    set_param(mdl, 'StopTime', sprintf('%.17g', (n - 1) * job.ts));

    % Outputs come from sim, coverage from cvsim (the model is deterministic).
    % This avoids depending on the cvsim output arguments of one release.
    if h.nOut > 0
        simOut = sim(mdl, 'ReturnWorkspaceOutputs', 'on');
        yout = simOut.get('yout');
        if numel(yout.signals) ~= h.nOut
            error('mut:sim', 'Expected %d outputs, got %d.', h.nOut, numel(yout.signals));
        end
        for p = 1:h.nOut
            v = double(yout.signals(p).values);
            v = v(:)';
            if numel(v) == 1 && n > 1
                v = repmat(v, 1, n);
                rows{end+1, 1} = {'warn', sprintf('Case %d output %d is constant; repeated.', no, p)}; %#ok<AGROW>
            elseif numel(v) ~= n
                rows{end+1, 1} = {'warn', sprintf('Case %d output %d: %d samples for %d steps.', ...
                    no, p, numel(v), n)}; %#ok<AGROW>
            end
            rows{end+1, 1} = {'y', sprintf('%d', no), sprintf('%d', p), ...
                strtrim(sprintf('%.17g ', v))}; %#ok<AGROW>
        end
    end

    if job.cov
        one = cvsim(cvt);
        if isempty(total)
            total = one;
        else
            total = total + one;
        end
    end
end

if job.cov
    local_progress(job.progFile, 'coverage');
    rows = [rows; local_coverage(total, h, job)];
    htmlFile = fullfile(job.jobDir, 'coverage.html');
    try
        try
            cvhtml(htmlFile, total, '-sRT=0');  % do not open the browser
        catch
            cvhtml(htmlFile, total);
        end
        rows{end+1, 1} = {'html', htmlFile};
    catch err
        rows{end+1, 1} = {'warn', ['cvhtml failed: ' err.message]};
    end
end
end

function v = local_cast(v, type)
switch type
    case 'boolean'
        v = v ~= 0;
    case {'double', 'single', 'int8', 'uint8', 'int16', 'uint16', 'int32', 'uint32'}
        v = cast(v, type);
    otherwise
        error('mut:unsupported', 'Input data type %s is not supported.', type);
end
end

function rows = local_coverage(data, h, job)
rows = {};
metrics = {'Decision', 'Condition', 'MCDC'};
listed = zeros(3, 2);
failed = 0;
failMsg = '';

sutH = get_param(h.sut, 'Handle');
sutName = getfullname(sutH);
blocks = find_system(sutH, 'LookUnderMasks', 'all', 'FollowLinks', 'on', 'Type', 'block');

% MATLAB Function / Truth Table blocks: query with descendants, skip children.
whole = {};
charts = {};
paths = cell(numel(blocks), 1);
sfType = cell(numel(blocks), 1);
for i = 1:numel(blocks)
    paths{i} = getfullname(blocks(i));
    sfType{i} = '';
    try
        if strcmp(get_param(blocks(i), 'BlockType'), 'SubSystem')
            sfType{i} = get_param(blocks(i), 'SFBlockType');
        end
    catch
        % parameter not present
    end
    if ~isempty(sfType{i}) && ~strcmp(sfType{i}, 'NONE')
        if strcmp(sfType{i}, 'Chart')
            charts{end+1} = paths{i}; %#ok<AGROW>
        else
            whole{end+1} = paths{i}; %#ok<AGROW>
        end
    end
end

seen = {};
for i = 1:numel(blocks)
    p = paths{i};
    skip = false;
    for k = 1:numel(whole)
        if strncmp(p, [whole{k} '/'], numel(whole{k}) + 1)
            skip = true;
        end
    end
    if skip
        continue
    end
    ignore = ~any(strcmp(p, whole));
    for m = 1:3
        [list, ok, msg] = local_query(metrics{m}, data, blocks(i), [], ignore);
        if ~ok
            failed = failed + 1;
            failMsg = [p ': ' msg];
            continue
        end
        if any(strcmp(p, charts)) && ~isempty(list)
            seen{end+1} = local_signature(p, m, list); %#ok<AGROW>
        end
        add(m, p, '', list);
    end
end

% Stateflow objects (chart, states, transitions)
if ~isempty(charts)
    rt = sfroot;
    all_ = rt.find('-isa', 'Stateflow.Chart');
    for c = 1:numel(all_)
        chart = all_(c);
        cp = chart.Path;
        if ~any(strcmp(cp, charts))
            continue
        end
        objs = {chart};
        labels = {''};
        st = chart.find('-isa', 'Stateflow.State');
        for k = 1:numel(st)
            objs{end+1} = st(k); %#ok<AGROW>
            labels{end+1} = ['State ' st(k).Name]; %#ok<AGROW>
        end
        tr = chart.find('-isa', 'Stateflow.Transition');
        for k = 1:numel(tr)
            objs{end+1} = tr(k); %#ok<AGROW>
            labels{end+1} = ['Transition ' tr(k).LabelString ' (#' sprintf('%d', tr(k).SSIdNumber) ')']; %#ok<AGROW>
        end
        for k = 1:numel(objs)
            for m = 1:3
                [list, ok, msg] = local_query(metrics{m}, data, objs{k}, cp, true);
                if ~ok
                    failed = failed + 1;
                    failMsg = [cp ' ' labels{k} ': ' msg];
                    continue
                end
                if k == 1 && any(strcmp(local_signature(cp, m, list), seen))
                    continue  % already listed through the block path
                end
                add(m, cp, labels{k}, list);
            end
        end
    end
end

if failed > 0
    rows{end+1, 1} = {'warn', sprintf('%d coverage queries failed. Last: %s', failed, failMsg)};
end

% totals for the whole target, including all descendants
for m = 1:3
    switch m
        case 1
            v = decisioninfo(data, sutH);
        case 2
            v = conditioninfo(data, sutH);
        case 3
            v = mcdcinfo(data, sutH);
    end
    if isempty(v)
        v = [0 0];
    end
    rows{end+1, 1} = {'cov', metrics{m}, sprintf('%d', v(1)), sprintf('%d', v(2))}; %#ok<AGROW>
    if any(listed(m, :) ~= v(1:2))
        rows{end+1, 1} = {'warn', sprintf(['%s: listed objectives %d/%d differ from the ' ...
            'total %d/%d. Check the HTML report.'], metrics{m}, listed(m, 1), listed(m, 2), v(1), v(2))}; %#ok<AGROW>
    end
end

    function add(m, path_, label, list)
        if strcmp(path_, sutName) || strncmp(path_, [sutName '/'], numel(sutName) + 1)
            path_ = [job.block path_(numel(sutName)+1:end)];
        end
        for q = 1:size(list, 1)
            descr = list{q, 1};
            if ~isempty(label)
                descr = [label ': ' descr]; %#ok<AGROW>
            end
            listed(m, 1) = listed(m, 1) + list{q, 2};
            listed(m, 2) = listed(m, 2) + 1;
            rows{end+1, 1} = {'obj', metrics{m}, path_, descr, sprintf('%d', list{q, 2}), ''}; %#ok<AGROW>
        end
    end
end

function s = local_signature(p, m, list)
s = sprintf('%s|%d', p, m);
for i = 1:size(list, 1)
    s = sprintf('%s|%s=%d', s, list{i, 1}, list{i, 2});
end
end

function [list, ok, msg] = local_query(metric, data, obj, chartPath, ignore)
% list: N x 2 cell {description, achieved}
list = cell(0, 2);
ok = true;
msg = '';
try
    [v, d] = local_info(metric, data, obj, ignore);
catch err
    if isempty(chartPath)
        ok = false;
        msg = err.message;
        return
    end
    try
        [v, d] = local_info(metric, data, {chartPath, obj}, ignore);
    catch err2
        ok = false;
        msg = err2.message;
        return
    end
end
if isempty(v) || isempty(d)
    return
end
try
    for k = 1:numel(d)
        switch metric
            case 'Decision'
                if ~isfield(d(k), 'decision')
                    continue
                end
                for i = 1:numel(d(k).decision)
                    dc = d(k).decision(i);
                    for j = 1:numel(dc.outcome)
                        oc = dc.outcome(j);
                        if local_flag(oc, 'isFiltered')
                            continue
                        end
                        hit = oc.executionCount > 0 || local_flag(oc, 'isJustified');
                        list(end+1, :) = {[dc.text ' = ' oc.text], double(hit)}; %#ok<AGROW>
                    end
                end
            case 'Condition'
                if ~isfield(d(k), 'condition')
                    continue
                end
                for i = 1:numel(d(k).condition)
                    cd_ = d(k).condition(i);
                    if local_flag(cd_, 'isFiltered')
                        continue
                    end
                    j = local_flag(cd_, 'isJustified');
                    list(end+1, :) = {[cd_.text ' = true'], double(cd_.trueCnts > 0 || j)}; %#ok<AGROW>
                    list(end+1, :) = {[cd_.text ' = false'], double(cd_.falseCnts > 0 || j)}; %#ok<AGROW>
                end
            case 'MCDC'
                if ~isfield(d(k), 'condition')
                    continue
                end
                head = '';
                if isfield(d(k), 'text')
                    head = [d(k).text ' : '];
                end
                for i = 1:numel(d(k).condition)
                    cd_ = d(k).condition(i);
                    if local_flag(cd_, 'isFiltered')
                        continue
                    end
                    hit = cd_.achieved || local_flag(cd_, 'isJustified');
                    list(end+1, :) = {[head cd_.text], double(hit)}; %#ok<AGROW>
                end
        end
    end
catch err
    ok = false;
    msg = ['unexpected description structure: ' err.message];
end
end

function [v, d] = local_info(metric, data, obj, ignore)
switch metric
    case 'Decision'
        [v, d] = decisioninfo(data, obj, ignore);
    case 'Condition'
        [v, d] = conditioninfo(data, obj, ignore);
    case 'MCDC'
        [v, d] = mcdcinfo(data, obj, ignore);
end
end

function tf = local_flag(s, name)
tf = isfield(s, name) && ~isempty(s.(name)) && logical(s.(name)(1));
end

function local_progress(file, msg)
fid = fopen(file, 'a', 'n', 'UTF-8');
if fid >= 0
    fprintf(fid, '%s\n', msg);
    fclose(fid);
end
end
