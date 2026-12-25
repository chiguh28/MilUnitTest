function [name, rows] = mut_load(libFile)
%MUT_LOAD Load the model/library and make its constants available in base.
% rows: result rows (warn lines).

rows = {};
[folder, name, ext] = fileparts(libFile);
if exist(libFile, 'file') == 0
    error('mut:lib', 'Model file not found: %s', libFile);
end
if isempty(ext)
    error('mut:lib', 'Model path needs an extension (.slx or .mdl): %s', libFile);
end
addpath(folder, '-begin');

wasOpen = bdIsLoaded(name);
if wasOpen
    opened = get_param(name, 'FileName');
    if ~strcmpi(local_norm(opened), local_norm(libFile))
        % same name, different folder (e.g. previous version)
        if strcmp(get_param(name, 'Dirty'), 'on')
            error('mut:lib', ['A different "%s" is open with unsaved changes: %s. ' ...
                'Save or close it first.'], name, opened);
        end
        close_system(name, 0);
        wasOpen = false;
        rows{end+1, 1} = {'warn', ['Closed the already open ' opened ...
            ' to load ' libFile '. It is not reopened.']};
    end
end

% Callbacks often run the constants by name. The current folder wins over the
% path, so this picks the M files next to this version (mut_main restores pwd).
cd(folder);

before = evalin('base', 'who');
if ~wasOpen
    % PreLoadFcn / PostLoadFcn run here. OpenFcn does not (handled below).
    load_system(libFile);
end
added = setdiff(evalin('base', 'who'), before);

% Fallback: constants may be loaded by OpenFcn or must be re-read for an
% already open model, so run the script M files of the folder.
if wasOpen || isempty(added)
    files = dir(fullfile(folder, '*.m'));
    names = sort({files.name});
    for i = 1:numel(names)
        file = fullfile(folder, names{i});
        if strncmpi(names{i}, 'mut_', 4)
            continue
        end
        try
            if local_is_script(file)
                evalin('base', ['run(''' strrep(file, '''', '''''') ''')']);
            end
        catch err
            rows{end+1, 1} = {'warn', ['M file failed: ' names{i} ': ' err.message]}; %#ok<AGROW>
        end
    end
end
rows = [rows; local_load_objects(folder)];
end

function rows = local_load_objects(folder)
% Signal objects are kept in a data dictionary (.sldd) next to the model.
% The harness is not linked to the dictionary, because a linked model of
% R2015a may not see the base workspace (not verified). The objects are
% copied to base instead. Only objects are copied (class with a package name),
% so that plain numbers cannot replace the constants of the M files.
% They always overwrite base: another version of the model may have run before.
rows = {};
files = dir(fullfile(folder, '*.sldd'));
for i = 1:numel(files)
    dd = [];
    try
        dd = Simulink.data.dictionary.open(fullfile(folder, files(i).name));
        entries = find(getSection(dd, 'Design Data'));
        for k = 1:numel(entries)
            value = getValue(entries(k));
            if any(class(value) == '.')
                assignin('base', entries(k).Name, value);
            end
        end
    catch err
        rows{end+1, 1} = {'warn', ['Data dictionary failed: ' files(i).name ': ' err.message]}; %#ok<AGROW>
    end
    if ~isempty(dd)
        close(dd);
    end
end
end

function p = local_norm(p)
p = strrep(p, '/', filesep);
p = strrep(p, '\', filesep);
end

function tf = local_is_script(file)
% A script is a file whose first code line is not function/classdef.
fid = fopen(file, 'r');
if fid < 0
    error('mut:load', 'Cannot open %s', file);
end
closer = onCleanup(@() fclose(fid));
tf = false;
depth = 0;
first = true;
line = fgetl(fid);
while ischar(line)
    s = strtrim(line);
    if first
        first = false;
        % drop a UTF-8 BOM read as bytes or as one char
        s = regexprep(s, ['^(' char([239 187 191]) '|' char(65279) ')'], '');
    end
    if strcmp(s, '%{')
        depth = depth + 1;
    elseif depth > 0
        if strcmp(s, '%}')
            depth = depth - 1;
        end
    elseif ~isempty(s) && s(1) ~= '%'
        tf = isempty(regexp(s, '^(function|classdef)(\W|$)', 'once'));
        return
    end
    line = fgetl(fid);
end
end
