// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Editing {
    // The files of the edited mod that an editing session reads and writes.
    public interface IStorage {
        string ReadScenePatchFile();
        void WriteScenePatchFile(string text);
        void DeleteScenePatchFile();
        string ReadModInfo();
        void WriteModInfo(string text);
    }
}
