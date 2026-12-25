% PreLoadFcn of Sample_Lib: constants (M file) and signal objects (MAT file)
Sample_Param;
if exist(fullfile(pwd, 'Sample_Signal.mat'), 'file') ~= 2
    Sample_MakeSignal(fullfile(pwd, 'Sample_Signal.mat'));
end
load(fullfile(pwd, 'Sample_Signal.mat'));
