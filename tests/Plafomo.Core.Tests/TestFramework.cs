using System;
using System.Collections.Generic;

namespace Plafomo.Tests
{
    /// <summary>Tiny assertion helpers.</summary>
    public static class Assert
    {
        public static void True(bool condition, string message)
        {
            if (!condition) throw new Exception("expected TRUE: " + message);
        }

        public static void False(bool condition, string message)
        {
            if (condition) throw new Exception("expected FALSE: " + message);
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(message + " — expected <" + Fmt(expected) + "> got <" + Fmt(actual) + ">");
        }

        public static void NotNull(object value, string message)
        {
            if (value == null) throw new Exception("expected non-null: " + message);
        }

        public static void Null(object value, string message)
        {
            if (value != null) throw new Exception("expected null: " + message + " (got " + value + ")");
        }

        public static void Contains(string haystack, string needle, string message)
        {
            if (haystack == null || haystack.IndexOf(needle, StringComparison.Ordinal) < 0)
                throw new Exception(message + " — <" + needle + "> not found in <" + Trunc(haystack) + ">");
        }

        public static void NotContains(string haystack, string needle, string message)
        {
            if (haystack != null && haystack.IndexOf(needle, StringComparison.Ordinal) >= 0)
                throw new Exception(message + " — <" + needle + "> unexpectedly found in <" + Trunc(haystack) + ">");
        }

        public static TException Throws<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException ex)
            {
                return ex;
            }
            catch (Exception ex)
            {
                throw new Exception(message + " — expected " + typeof(TException).Name + " but got " + ex.GetType().Name + ": " + ex.Message);
            }
            throw new Exception(message + " — expected " + typeof(TException).Name + " but nothing was thrown");
        }

        private static string Fmt(object o)
        {
            return o == null ? "null" : o.ToString();
        }

        private static string Trunc(string s)
        {
            if (s == null) return "null";
            return s.Length <= 120 ? s : s.Substring(0, 120) + "...";
        }
    }

    /// <summary>Console test runner.</summary>
    public static class TestRunner
    {
        private static int _passed;
        private static int _failed;

        public static void Test(string name, Action body)
        {
            try
            {
                body();
                _passed++;
                Console.WriteLine("  PASS  " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("  FAIL  " + name);
                Console.WriteLine("        :: " + ex.Message);
            }
        }

        public static int Summarize()
        {
            Console.WriteLine();
            Console.WriteLine("total " + (_passed + _failed) + "   passed " + _passed + "   failed " + _failed);
            if (_failed == 0)
            {
                Console.WriteLine("RESULT: ALL GREEN");
                return 0;
            }
            Console.WriteLine("RESULT: FAILURES PRESENT");
            return 1;
        }
    }
}
