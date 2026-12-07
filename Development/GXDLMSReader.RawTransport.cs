// --------------------------------------------------------------------------
// Gurux Ltd
//
// Copyright (c) Gurux Ltd.
//
// This file is part of Gurux Device Framework.
//
// Commit: $Format:%H$
// Date:   $Format:%cI$
//
// This software is available under either of the following licenses:
//
// 1. GNU General Public License, version 2 only (GPL-2.0-only).
//    See the LICENSE file included with this distribution.
//
// 2. A commercial license granted by Gurux Ltd under a separate written
//    agreement. Use under this option requires a valid commercial license
//    and is governed by the terms of that agreement.
//
// If you have not obtained a commercial license from Gurux Ltd,
// use of this software is governed by GPL-2.0-only.
//
// Commercial licensing: https://www.gurux.fi/
//
// SPDX-License-Identifier: GPL-2.0-only OR LicenseRef-Gurux-Commercial
// --------------------------------------------------------------------------

using System;
using System.Threading;
using System.Threading.Tasks;
using Gurux.Common;

namespace Gurux.DLMS.DeviceAccess
{
    public partial class GXDLMSReader
    {
        /// <summary>Opens and initializes the transport without sending SNRM, AARQ or authentication requests.</summary>
        /// <param name="cancellationToken">Cancellation observed while acquiring the session gate, opening and initializing the transport.</param>
        /// <returns>A task completed after transport initialization, or immediately when the media is already open.</returns>
        /// <remarks>
        /// Runs the configured media initializer or built-in IEC Mode E negotiation under the reader session gate.
        /// Mode E invokes OnModeE to configure 300 baud before opening and to apply the negotiated baud rate.
        /// Existing optical delays and packet timeouts apply. An already open transport is assumed prepared;
        /// close it before calling this method when optical negotiation must be repeated. Application association
        /// and link negotiation remain caller-owned, and this operation does not mark the reader connected.
        /// Initialization failures close the media. Use a separate reader for caller-owned associations and typed operations.
        /// </remarks>
        /// <exception cref="ObjectDisposedException">The reader has been disposed.</exception>
        /// <exception cref="OperationCanceledException">Opening, initialization or gate acquisition is canceled.</exception>
        /// <exception cref="TimeoutException">Opening or transport I/O exceeds its timeout.</exception>
        /// <exception cref="System.IO.IOException">The transport fails during initialization.</exception>
        /// <exception cref="InvalidOperationException">Built-in Mode E requires an OnModeE callback.</exception>
        /// <exception cref="Exception">The optical identification or negotiated baud-rate code is invalid.</exception>
        public Task PrepareTransportAsync(CancellationToken cancellationToken = default)
        {
            return ExecuteAsync(async () =>
            {
                if (Media.IsOpen)
                {
                    return;
                }

                try
                {
                    if (Client.InterfaceType == Enums.InterfaceType.HdlcWithModeE && initializeMedia == null && initializeMediaAsync == null)
                    {
                        await NotifyModeEAsync(ModeEOperation.InitModeE, 300).ConfigureAwait(false);
                    }

                    await PrepareMediaAsync().ConfigureAwait(false);
                }
                catch
                {
                    try
                    {
                        await Media.CloseAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                    }

                    throw;
                }
            }, cancellationToken, requireConnection: false);
        }

        /// <summary>Executes caller-owned raw framing under the reader session gate, opening the transport if needed.</summary>
        /// <typeparam name="T">The result produced by the raw exchange.</typeparam>
        /// <param name="exchange">Bounded asynchronous exchange using the supplied transport and cancellation token.</param>
        /// <param name="cancellationToken">Cancellation observed while acquiring the gate, opening the transport and in the exchange.</param>
        /// <returns>The caller's result, without DLMS response parsing, retries or association setup.</returns>
        /// <remarks>
        /// Intended for conformance tools that must retain malformed replies for their own assertions.
        /// The callback must implement its own receive deadline, must not retain the transport outside
        /// the callback, and must not invoke reader methods recursively. Opening is bounded by the
        /// reader packet timeout. I/O failure or cancellation closes the transport through the usual
        /// session cleanup. Returning null to represent expected silence leaves the transport open.
        /// Raw exchanges do not establish or update the reader's association state; use a separate
        /// reader instance for raw scenarios and typed operations. The caller owns any buffering scope.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The exchange callback is null.</exception>
        /// <exception cref="ObjectDisposedException">The reader has been disposed.</exception>
        /// <exception cref="OperationCanceledException">Opening, gate acquisition or the callback is cancelled.</exception>
        /// <exception cref="System.IO.IOException">The transport fails during opening or exchange.</exception>
        public Task<T> ExecuteRawTransportAsync<T>(Func<IGXAsyncMedia, CancellationToken, Task<T>> exchange, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(exchange);
            return ExecuteAsync(async () =>
            {
                if (!Media.IsOpen)
                {
                    using (var opening = CancellationTokenSource.CreateLinkedTokenSource(operationToken))
                    {
                        opening.CancelAfter(WaitTime);
                        await Media.OpenAsync(opening.Token).ConfigureAwait(false);
                    }
                }
                return await exchange(Media, operationToken).ConfigureAwait(false);
            }, cancellationToken, requireConnection: false);
        }
    }
}
