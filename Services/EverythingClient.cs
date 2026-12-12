using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace EverythingSearch.Services
{
    /// <summary>
    /// 通过 Everything 官方 SDK（Everything64.dll）查询文件索引。
    /// 比自己拼 WM_COPYDATA 协议稳定，DLL 随发布目录一起分发。
    /// </summary>
    public sealed class EverythingClient : IDisposable
    {
        private const int EverythingSortNameAscending = 1;
        private const int BufferChars = 2048;

        private readonly object _gate = new();
        private bool _unavailable;

        public bool TryQuery(string term, int maxResults, out List<string> paths)
        {
            paths = new List<string>();

            if (string.IsNullOrWhiteSpace(term))
                return true;

            lock (_gate)
            {
                if (_unavailable)
                    return false;

                try
                {
                    Everything_Reset();
                    Everything_SetSearchW(term);
                    Everything_SetMax((uint)Math.Max(1, maxResults));
                    Everything_SetSort(EverythingSortNameAscending);

                    if (!Everything_QueryW(true))
                    {
                        _unavailable = Everything_GetLastError() == 1; // EVERYTHING_ERROR_MEMORY 之外都保留可重试
                        return false;
                    }

                    var count = (int)Everything_GetNumResults();
                    var buffer = new char[BufferChars];

                    for (var i = 0; i < count && i < maxResults; i++)
                    {
                        var length = Everything_GetResultFullPathNameW((uint)i, buffer, BufferChars);
                        if (length <= 0)
                            continue;

                        var text = new string(buffer, 0, Math.Min((int)length, BufferChars)).TrimEnd('\0');
                        if (text.Length > 0)
                            paths.Add(text);
                    }

                    return true;
                }
                catch (DllNotFoundException)
                {
                    _unavailable = true;
                    return false;
                }
                catch (EntryPointNotFoundException)
                {
                    _unavailable = true;
                    return false;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void Dispose()
        {
            // SDK 无显式释放接口，保留以统一调用方式。
        }

        [DllImport("Everything64.dll", CharSet = CharSet.Unicode)]
        private static extern void Everything_Reset();

        [DllImport("Everything64.dll", CharSet = CharSet.Unicode)]
        private static extern void Everything_SetSearchW(string lpString);

        [DllImport("Everything64.dll")]
        private static extern void Everything_SetMax(uint dwMax);

        [DllImport("Everything64.dll")]
        private static extern void Everything_SetSort(uint dwSortType);

        [DllImport("Everything64.dll")]
        private static extern bool Everything_QueryW(bool bWait);

        [DllImport("Everything64.dll")]
        private static extern uint Everything_GetNumResults();

        [DllImport("Everything64.dll", CharSet = CharSet.Unicode)]
        private static extern uint Everything_GetResultFullPathNameW(uint nIndex, [Out] char[] lpString, uint nMaxCount);

        [DllImport("Everything64.dll")]
        private static extern uint Everything_GetLastError();
    }
}
