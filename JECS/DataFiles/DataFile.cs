using JECS.Abstractions;
using JECS.UnityStuff;
using System;
using System.IO;
using System.Text;

namespace JECS
{
    /// <summary>
    /// Represents a JECS file in system storage.
    /// </summary>
    public class DataFile : ReadableWritableDataFile, IDataFileOnDisk
    {
        /// <summary>
        /// Creates a new <see cref="DataFile"/> object, using a text file in Unity's Resources folder for the default file text.
        /// </summary>
        /// <param name="path"> The path of the file. Can be either absolute or relative to the default path. </param>
        /// <param name="defaultFile"> The path of the default file, relative to any Resources parent. </param>
        /// <returns></returns>
        public static DataFile WithDefaultFile(string path, string defaultFile)
        {
            string defaultFileText = ResourcesUtilities.ReadTextFromFile(defaultFile);
            return new DataFile(path, defaultFileText);
        }


        /// <summary>
        /// Creates a new DataFile object corresponding to a JECS file in system storage.
        /// </summary>
        /// <param name="path"> The path of the file. Can be either absolute or relative to the default path. </param>
        /// <param name="defaultFileText"> If there isn't already a file at the path, one can be created from the text supplied here. </param>
        public DataFile(string path, string defaultFileText = null) : base(defaultFileText)
        {
            path = JecsUtilities.AbsoluteJecsPath(path);
            this.FilePath = path;

            if (!JecsUtilities.JecsFileExists(path))
            {
                Directory.CreateDirectory(new FileInfo(path).Directory.FullName);

                if (defaultFileText == null)
                    File.Create(path).Close(); // create empty file on disk
                else
                    WriteAllTextSafely(path, defaultFileText);
            }

            this.ReloadAllData();
        }

        /// <inheritdoc/>
        protected override string GetSavedText()
        {
            lock (FileSystemReadWriteLock)
            {
                if (File.Exists(FilePath))
                {
                    LastKnownWriteTimeUTC = this.GetCurrentLastWriteTimeUTC();
                    return File.ReadAllText(FilePath);
                }

                return String.Empty;
            }
        }

        /// <inheritdoc/>
        protected override void SetSavedText(string text)
        {
            lock (FileSystemReadWriteLock)
            {
                WriteAllTextSafely(FilePath, text);
                LastKnownWriteTimeUTC = this.GetCurrentLastWriteTimeUTC();
            }
        }

        /// <inheritdoc/>
        public override string Identifier => FilePath;



        #region IDataFileOnDisk implementation
        // this code is copied between DataFile and ReadOnlyDataFile.
        // todo: once we upgrade to c# 8, this can probably be abstracted to a default interface implementation.

        /// <inheritdoc/>
        public string FilePath { get; protected set; }
        /// <inheritdoc/>
        public string FileName => Path.GetFileNameWithoutExtension(FilePath);
        /// <inheritdoc/>
        public long SizeOnDisk => new FileInfo(FilePath).Length;


        // For the below members, don't make them directly public; it'll just clutter the public API for this class.

        object IDataFileOnDisk.FileSystemReadWriteLock => FileSystemReadWriteLock;
        private readonly object FileSystemReadWriteLock = new object();

        DateTime IDataFileOnDisk.LastKnownWriteTimeUTC => LastKnownWriteTimeUTC;
        private DateTime LastKnownWriteTimeUTC;

        #endregion


        // Like File.WriteAllText, but a crash or power loss partway through can't leave the file corrupted.
        // The text is written to a temporary file and fully flushed to disk. Then this temporary file becomes the real file via File.Move or File.Replace.
        // We did actually run into this issue in production (https://github.com/MouseHatGames/Logic-World/issues/642) which is why I'm replacing our calls to File.WriteAllText with this function.
        // Todo: this should be moved to juca, along with more generic functions to write more kinds of data safely, and async methods.
        static void WriteAllTextSafely(string path, string text)
        {
            string tempPath = path + ".tmp";
            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);

            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);

                // Call stream.Flush(flushToDisk: true) so we're absolutely certain the data has made it to disk, and isn't just in the OS's memory cache.
                stream.Flush(flushToDisk: true);
            }

            try
            {
                if (File.Exists(path))
                    File.Replace(tempPath, path, destinationBackupFileName: null);
                else
                    File.Move(tempPath, path);
            }
            catch (IOException)
            {
                // According to their docs, File.Replace and File.Move can fail sometimes. I'm not sure in what circumstances exactly, maybe when another program has the destination file open?
                // If that happens, try using File.Copy as a fallback. This is still safer than writing the data directly, because the data in the temp file has already been flushed.
                // File.Copy can also fail, if that happens, I guess we're fucked
                File.Copy(tempPath, path, overwrite: true);
                File.Delete(tempPath);
            }
        }
    }
}
