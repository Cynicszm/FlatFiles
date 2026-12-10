using System.Collections.Generic;

namespace FlatFiles.TypeMapping
{
    /// <summary>
    ///     Questions a selector asks about the assemblers behind it.
    /// </summary>
    internal static class SelectorAssemblers
    {
        /// <summary>
        ///     Whether any mapping behind a selector gives a column context to code outside the library.
        /// </summary>
        /// <param name="assemblers">The assembler of every mapping the selector can choose.</param>
        /// <returns>True if any one of them hands the context out.</returns>
        /// <remarks>
        ///     Which mapping takes a record is not known until the record is read, so the answer covers all of
        ///     them. One mapping with a custom reader is enough to stop the whole selector sharing a context.
        /// </remarks>
        public static bool HandsOutContext( IEnumerable<IObjectAssembler> assemblers )
        {
            foreach (var assembler in assemblers)
            {
                if (assembler.HandsOutContext)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
