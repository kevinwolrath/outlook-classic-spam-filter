using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpamFilter.Core;
using SpamFilter.Core.Processing;
using SpamFilter.Core.Training;
using SpamFilter.Storage;

namespace SpamFilter.UI
{
    public sealed class AccountInfo
    {
        public AccountInfo(string storeId, string displayName, bool isImap, string defaultJunkFolderPath)
        {
            StoreId = storeId;
            DisplayName = displayName;
            IsImap = isImap;
            DefaultJunkFolderPath = defaultJunkFolderPath ?? string.Empty;
        }

        public string StoreId { get; }

        public string DisplayName { get; }

        public bool IsImap { get; }

        public string DefaultJunkFolderPath { get; }
    }

    /// <summary>Services the management windows need from the hosting add-in. All members are called on the UI thread.</summary>
    public interface ISpamFilterHost
    {
        FilterSettings GetSettings();

        void SaveSettings(FilterSettings settings);

        IReadOnlyList<AccountInfo> GetAccounts();

        /// <summary>Shows Outlook's folder picker. Returns null when cancelled.</summary>
        FolderRef PickFolder();

        string DescribeFolder(string folderId);

        SpamFilterDatabase Database { get; }

        SenderListRepository Lists { get; }

        QuarantineRepository Quarantine { get; }

        StatisticsRepository Statistics { get; }

        SqliteTrainingStore Training { get; }

        TrainingDataPorter Porter { get; }

        string LogDirectory { get; }

        string BackupDirectory { get; }

        RestoreOutcome Restore(long recordId, bool trainAsLegitimate);

        /// <summary>Trains a quarantined message as spam (confirms the decision) without moving it.</summary>
        bool ConfirmSpam(long recordId);

        Task<BulkTrainingSummary> TrainFromFolderAsync(FolderRef folder, BulkTrainingOptions options, IProgress<BulkTrainingProgress> progress, CancellationToken cancellationToken);
    }
}
