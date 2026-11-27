using System.Text.Json;
using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;

namespace PaymentTracker.Core.Services;

public sealed record QrVerificationResult(
    QrVerificationVerdict Verdict,
    string Title,
    string Subtitle,
    Payment? Payment = null,
    CashTurnover? Turnover = null,
    string? RoomInviteKey = null);

public sealed class LedgerWorkspaceService
{
    private readonly ILocalWorkspaceStore _store;
    private readonly ISessionService _session;
    private readonly ISecretStore _secretStore;
    private readonly IFeatureGate _featureGate;
    private readonly IDeviceInfoService _deviceInfo;

    public LedgerWorkspaceService(
        ILocalWorkspaceStore store,
        ISessionService session,
        ISecretStore secretStore,
        IFeatureGate featureGate,
        IDeviceInfoService deviceInfo)
    {
        _store = store;
        _session = session;
        _secretStore = secretStore;
        _featureGate = featureGate;
        _deviceInfo = deviceInfo;
    }

    public static string SecretKeyForRoom(string roomId) => $"room_signing_secret_{roomId}";

    public async Task<Room> EnsureGuestWorkspaceAsync()
    {
        var rooms = await _store.GetRoomsAsync();
        var guestRoom = rooms.FirstOrDefault(r => !r.IsDeleted && r.IsLocalWorkspace);
        if (guestRoom is not null)
        {
            await EnsureRoomSecretExistsAsync(guestRoom.Id);
            await _session.SetActiveRoomIdAsync(guestRoom.Id);
            return guestRoom;
        }

        var now = DateTime.UtcNow.Ticks;
        var roomId = Guid.NewGuid().ToString("D");
        var secret = RoomSecurityService.GenerateSigningSecretHex();
        await _secretStore.SetAsync(SecretKeyForRoom(roomId), secret);

        guestRoom = new Room
        {
            Id = roomId,
            Name = "Personal Ledger",
            OrganizationSubtitle = "Local Device Workspace",
            RoomKey = RoomSecurityService.GenerateRoomKey(),
            OwnerUserId = _session.Current.UserId,
            OwnerName = _session.Current.DisplayName,
            RequireApproval = false,
            IsLocalWorkspace = true,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.LocalOnly
        };

        await _store.UpsertRoomAsync(guestRoom);
        await _store.UpsertMemberAsync(new RoomMember
        {
            RoomId = roomId,
            UserId = _session.Current.UserId,
            UserName = _session.Current.DisplayName,
            UserEmail = _session.Current.Email,
            Role = RoomRole.Owner,
            Status = MemberStatus.Active,
            DeviceInfo = _deviceInfo.GetDeviceSummary(),
            JoinedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = SyncState.LocalOnly
        });

        await _session.SetActiveRoomIdAsync(roomId);
        return guestRoom;
    }

    public async Task<string> EnsureRoomSecretExistsAsync(string roomId)
    {
        var key = SecretKeyForRoom(roomId);
        var existing = await _secretStore.GetAsync(key);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            return existing;
        }
        var created = RoomSecurityService.GenerateSigningSecretHex();
        await _secretStore.SetAsync(key, created);
        return created;
    }

    public async Task<RoomRole> GetCurrentUserRoleAsync(Room room)
    {
        if (room.IsLocalWorkspace || _session.Current.Mode == AccountMode.Guest)
        {
            return RoomRole.Owner;
        }
        if (string.Equals(room.OwnerUserId, _session.Current.UserId, StringComparison.Ordinal))
        {
            return RoomRole.Owner;
        }
        var member = await _store.GetMemberAsync(room.Id, _session.Current.UserId);
        return member?.Role ?? RoomRole.Auditor;
    }

    public async Task<(Room Room, RoomRole Role)> RequireWriteAccessAsync(string roomId, bool ownerOnly = false)
    {
        var room = await _store.GetRoomAsync(roomId)
                   ?? throw new DomainRuleException("Active room was not found.");

        if (room.IsArchived)
        {
            throw new DomainRuleException("This room is archived and read-only.");
        }

        var role = await GetCurrentUserRoleAsync(room);
        if (ownerOnly && role != RoomRole.Owner)
        {
            throw new DomainRuleException("Only the Room Owner can perform this action.");
        }
        if (!ownerOnly && role == RoomRole.Auditor)
        {
            throw new DomainRuleException("Auditors have read-only access in this room.");
        }

        if (_session.Current.Mode == AccountMode.Cloud && !room.IsLocalWorkspace)
        {
            var entitlements = await _store.GetEntitlementsAsync();
            var allRooms = await _store.GetRoomsAsync();
            if (_featureGate.IsRoomOverLimitReadOnly(_session.Current.Mode, entitlements, room, allRooms))
            {
                throw new DomainRuleException(
                    "This room is temporarily read-only because your Free plan is limited to 2 active cloud rooms.",
                    FeatureGateResult.HitLimit(Feature.CreateCloudRoom, 2, "Upgrade to Pro Monthly or archive another room to resume editing."));
            }
        }

        return (room, role);
    }

    public async Task<Section> CreateSectionAsync(
        string roomId,
        string name,
        string description,
        decimal targetFeeAmount,
        string? parentSectionId = null,
        long? dueDate = null)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var cleanName = name.Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new DomainRuleException("Folder name is required.");
        }
        if (targetFeeAmount < 0m)
        {
            throw new DomainRuleException("Target fee amount cannot be negative.");
        }

        if (!string.IsNullOrWhiteSpace(parentSectionId))
        {
            var parent = await _store.GetSectionAsync(parentSectionId)
                         ?? throw new DomainRuleException("Parent folder not found.");
            if (!string.Equals(parent.RoomId, roomId, StringComparison.Ordinal))
            {
                throw new DomainRuleException("Parent folder belongs to a different room.");
            }
            if (parent.IsSubfolder)
            {
                throw new DomainRuleException("Subfolders cannot contain nested subfolders.");
            }
        }

        var now = DateTime.UtcNow.Ticks;
        var section = new Section
        {
            RoomId = roomId,
            ParentSectionId = string.IsNullOrWhiteSpace(parentSectionId) ? null : parentSectionId,
            Name = cleanName,
            Description = description?.Trim() ?? string.Empty,
            TargetFeeAmount = targetFeeAmount,
            DueDate = dueDate,
            MergeGrossToParent = false,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = InitialSyncState(room)
        };

        await _store.UpsertSectionAsync(section);
        await EnqueueIfCloudAsync(room, "Section", section.Id, SyncOperation.Upsert, section);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.FolderCreated,
            section.Id,
            section.Name,
            null,
            $"Created {(section.IsSubfolder ? "subfolder" : "folder")} \"{section.Name}\" (Target: {CurrencyFormatter.FormatPhp(section.TargetFeeAmount)})");

        return section;
    }

    public async Task UpdateSectionMergeAsync(string roomId, string sectionId, bool mergeGrossToParent)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var section = await _store.GetSectionAsync(sectionId)
                      ?? throw new DomainRuleException("Folder not found.");
        if (!section.IsSubfolder)
        {
            throw new DomainRuleException("Only subfolders can merge gross collections into a parent folder.");
        }

        section.MergeGrossToParent = mergeGrossToParent;
        section.UpdatedAt = DateTime.UtcNow.Ticks;
        section.SyncState = InitialSyncState(room);

        await _store.UpsertSectionAsync(section);
        await EnqueueIfCloudAsync(room, "Section", section.Id, SyncOperation.Upsert, section);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.FolderMergeUpdated,
            section.Id,
            section.Name,
            null,
            $"Updated merge gross to parent for \"{section.Name}\": {(mergeGrossToParent ? "ENABLED" : "DISABLED")}");
    }

    public async Task DeleteSectionAsync(string roomId, string sectionId)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var section = await _store.GetSectionAsync(sectionId)
                      ?? throw new DomainRuleException("Folder not found.");

        var now = DateTime.UtcNow.Ticks;
        section.IsDeleted = true;
        section.UpdatedAt = now;
        section.SyncState = InitialSyncState(room);
        await _store.UpsertSectionAsync(section);
        await EnqueueIfCloudAsync(room, "Section", section.Id, SyncOperation.Delete, section);

        var allSections = await _store.GetSectionsAsync(roomId);
        foreach (var child in allSections.Where(s => !s.IsDeleted && string.Equals(s.ParentSectionId, sectionId, StringComparison.Ordinal)))
        {
            child.IsDeleted = true;
            child.UpdatedAt = now;
            child.SyncState = InitialSyncState(room);
            await _store.UpsertSectionAsync(child);
            await EnqueueIfCloudAsync(room, "Section", child.Id, SyncOperation.Delete, child);
        }

        await AppendAuditAsync(
            room,
            role,
            AuditActions.FolderDeleted,
            section.Id,
            section.Name,
            null,
            $"Deleted folder \"{section.Name}\"");
    }

    public async Task<Payment> RecordPaymentAsync(
        string roomId,
        string sectionId,
        string firstName,
        string lastName,
        string? rawStudentNumber,
        string purpose,
        decimal amount,
        string paymentMode,
        string? referenceNumber,
        string? localProofPath,
        string? duplicateOverrideReason = null)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var section = await _store.GetSectionAsync(sectionId)
                      ?? throw new DomainRuleException("Section folder not found.");

        var cleanFirst = firstName.Trim();
        var cleanLast = lastName.Trim();
        var cleanPurpose = purpose.Trim();
        if (string.IsNullOrWhiteSpace(cleanFirst) || string.IsNullOrWhiteSpace(cleanLast))
        {
            throw new DomainRuleException("Student first and last name are required.");
        }
        if (string.IsNullOrWhiteSpace(cleanPurpose))
        {
            throw new DomainRuleException("Payment purpose is required.");
        }
        if (amount <= 0m)
        {
            throw new DomainRuleException("Payment amount must be greater than ₱0.00.");
        }
        if (!room.IsPaymentModeEnabled(paymentMode))
        {
            throw new DomainRuleException($"Payment mode \"{paymentMode}\" is disabled in this room.");
        }

        var (snValid, normalizedSn, snErr) = PaymentValidationHelper.ValidateAndNormalizeStudentNumber(rawStudentNumber);
        if (!snValid)
        {
            throw new DomainRuleException(snErr!);
        }

        var hasProof = !string.IsNullOrWhiteSpace(localProofPath);
        var (proofValid, proofErr) = PaymentValidationHelper.ValidateOnlineProof(
            paymentMode,
            referenceNumber,
            hasProof,
            room.RequireProofPhotoForOnline);
        if (!proofValid)
        {
            throw new DomainRuleException(proofErr!);
        }

        var now = DateTime.UtcNow.Ticks;
        var prefix = room.GetCleanReceiptPrefix();
        var receiptNo = SignatureService.GenerateReceiptNo(prefix, now);
        var amountDue = section.TargetFeeAmount > 0m ? section.TargetFeeAmount : amount;
        var remaining = section.TargetFeeAmount > 0m ? Math.Max(0m, section.TargetFeeAmount - amount) : 0m;
        var status = remaining > 0m ? PaymentStatus.Partial : PaymentStatus.Paid;

        var identityKey = DuplicatePaymentGuard.BuildStudentIdentityKey(
            sectionId, cleanFirst, cleanLast, normalizedSn, cleanPurpose, section.TargetFeeAmount);

        var payment = new Payment
        {
            RoomId = roomId,
            SectionId = sectionId,
            SectionName = section.Name,
            ReceiptNo = receiptNo,
            FirstName = cleanFirst,
            LastName = cleanLast,
            StudentNumber = normalizedSn,
            StudentIdentityKey = identityKey,
            Purpose = cleanPurpose,
            Amount = amount,
            AmountDue = amountDue,
            RemainingBalance = remaining,
            PaymentMode = paymentMode.Trim(),
            ReferenceNumber = string.IsNullOrWhiteSpace(referenceNumber) ? null : referenceNumber.Trim(),
            LocalProofPath = localProofPath,
            Status = status,
            DuplicateOverrideReason = string.IsNullOrWhiteSpace(duplicateOverrideReason) ? null : duplicateOverrideReason.Trim(),
            ActorUserId = _session.Current.UserId,
            ActorName = _session.Current.DisplayName,
            ActorRole = role,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = InitialSyncState(room)
        };

        var secret = await EnsureRoomSecretExistsAsync(roomId);
        payment.Signature = SignatureService.ComputePaymentSignature(secret, payment);

        await _store.UpsertPaymentAsync(payment);
        await EnqueueIfCloudAsync(room, "Payment", payment.Id, SyncOperation.Upsert, payment);

        var action = string.IsNullOrWhiteSpace(payment.DuplicateOverrideReason)
            ? AuditActions.PaymentRecorded
            : AuditActions.DuplicatePaymentOverride;

        await AppendAuditAsync(
            room,
            role,
            action,
            sectionId,
            section.Name,
            payment.ReceiptNo,
            $"Recorded {payment.Status} payment {CurrencyFormatter.FormatPhp(payment.Amount)} ({payment.PaymentMode}) for {payment.FullName}"
            + (string.IsNullOrWhiteSpace(payment.DuplicateOverrideReason) ? string.Empty : $" | Override Reason: {payment.DuplicateOverrideReason}"));

        return payment;
    }

    public async Task<Payment> ApplyInstallmentToPartialAsync(
        string roomId,
        Payment existingPartial,
        decimal additionalAmount,
        string paymentMode,
        string? referenceNumber,
        string? localProofPath)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        if (additionalAmount <= 0m)
        {
            throw new DomainRuleException("Installment amount must be greater than ₱0.00.");
        }

        var hasProof = !string.IsNullOrWhiteSpace(localProofPath) ||
                       !string.IsNullOrWhiteSpace(existingPartial.LocalProofPath) ||
                       !string.IsNullOrWhiteSpace(existingPartial.RemoteProofUrl);
        var (proofValid, proofErr) = PaymentValidationHelper.ValidateOnlineProof(
            paymentMode, referenceNumber, hasProof, room.RequireProofPhotoForOnline);
        if (!proofValid)
        {
            throw new DomainRuleException(proofErr!);
        }

        var beforeAmount = existingPartial.Amount;
        var beforeRemaining = existingPartial.RemainingBalance;

        existingPartial.Amount += additionalAmount;
        existingPartial.RemainingBalance = Math.Max(0m, existingPartial.AmountDue - existingPartial.Amount);
        existingPartial.Status = existingPartial.RemainingBalance > 0m ? PaymentStatus.Partial : PaymentStatus.Paid;
        existingPartial.PaymentMode = paymentMode.Trim();
        if (!string.IsNullOrWhiteSpace(referenceNumber))
        {
            existingPartial.ReferenceNumber = referenceNumber.Trim();
        }
        if (!string.IsNullOrWhiteSpace(localProofPath))
        {
            existingPartial.LocalProofPath = localProofPath;
        }

        var now = DateTime.UtcNow.Ticks;
        existingPartial.LastEditedByName = _session.Current.DisplayName;
        existingPartial.LastEditedAt = now;
        existingPartial.UpdatedAt = now;
        existingPartial.SyncState = InitialSyncState(room);

        var secret = await EnsureRoomSecretExistsAsync(roomId);
        existingPartial.Signature = SignatureService.ComputePaymentSignature(secret, existingPartial);

        await _store.UpsertPaymentAsync(existingPartial);
        await EnqueueIfCloudAsync(room, "Payment", existingPartial.Id, SyncOperation.Upsert, existingPartial);

        var diff = JsonSerializer.Serialize(new
        {
            reason = "Applied installment toward remaining balance",
            before = new { amount = beforeAmount, remainingBalance = beforeRemaining },
            after = new { amount = existingPartial.Amount, remainingBalance = existingPartial.RemainingBalance, status = existingPartial.Status.ToString() }
        });

        await AppendAuditAsync(
            room,
            role,
            AuditActions.ReceiptEdited,
            existingPartial.SectionId,
            existingPartial.SectionName,
            existingPartial.ReceiptNo,
            diff);

        return existingPartial;
    }

    public async Task<Payment> EditPaymentAsync(
        string roomId,
        string paymentId,
        string firstName,
        string lastName,
        string? rawStudentNumber,
        string purpose,
        decimal newAmount,
        string paymentMode,
        string? referenceNumber,
        string? localProofPath,
        string editReason)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var existing = await _store.GetPaymentByIdAsync(paymentId)
                       ?? throw new DomainRuleException("Receipt not found.");
        if (existing.IsVoided)
        {
            throw new DomainRuleException("Voided receipts cannot be edited.");
        }
        if (string.IsNullOrWhiteSpace(editReason))
        {
            throw new DomainRuleException("An edit reason is required.");
        }

        var (snValid, normalizedSn, snErr) = PaymentValidationHelper.ValidateAndNormalizeStudentNumber(rawStudentNumber);
        if (!snValid)
        {
            throw new DomainRuleException(snErr!);
        }

        var hasProof = !string.IsNullOrWhiteSpace(localProofPath) || !string.IsNullOrWhiteSpace(existing.RemoteProofUrl);
        var (proofValid, proofErr) = PaymentValidationHelper.ValidateOnlineProof(
            paymentMode, referenceNumber, hasProof, room.RequireProofPhotoForOnline);
        if (!proofValid)
        {
            throw new DomainRuleException(proofErr!);
        }

        var section = await _store.GetSectionAsync(existing.SectionId);
        var targetFee = section?.TargetFeeAmount ?? 0m;

        var sectionPayments = await _store.GetPaymentsBySectionAsync(existing.SectionId);
        var dup = DuplicatePaymentGuard.CheckDuplicate(
            sectionPayments,
            existing.SectionId,
            normalizedSn,
            firstName.Trim(),
            lastName.Trim(),
            purpose.Trim(),
            targetFee,
            excludePaymentId: existing.Id,
            excludeReceiptNo: existing.ReceiptNo);
        if (dup.HasDuplicate && string.IsNullOrWhiteSpace(existing.DuplicateOverrideReason))
        {
            throw new DomainRuleException(
                $"Edited name/student number collides with existing receipt {dup.ExistingPayment!.ReceiptNo} ({dup.ExistingPayment.FullName}).");
        }

        var beforeSnapshot = new
        {
            existing.FirstName,
            existing.LastName,
            existing.StudentNumber,
            existing.Purpose,
            existing.Amount,
            existing.PaymentMode,
            existing.ReferenceNumber
        };

        var now = DateTime.UtcNow.Ticks;
        existing.FirstName = firstName.Trim();
        existing.LastName = lastName.Trim();
        existing.StudentNumber = normalizedSn;
        existing.Purpose = purpose.Trim();
        existing.Amount = newAmount;
        existing.PaymentMode = paymentMode.Trim();
        existing.ReferenceNumber = string.IsNullOrWhiteSpace(referenceNumber) ? null : referenceNumber.Trim();
        existing.LocalProofPath = localProofPath;
        existing.AmountDue = targetFee > 0m ? targetFee : newAmount;
        existing.RemainingBalance = targetFee > 0m ? Math.Max(0m, targetFee - newAmount) : 0m;
        existing.Status = existing.RemainingBalance > 0m ? PaymentStatus.Partial : PaymentStatus.Paid;
        existing.StudentIdentityKey = DuplicatePaymentGuard.BuildStudentIdentityKey(
            existing.SectionId, existing.FirstName, existing.LastName, existing.StudentNumber, existing.Purpose, targetFee);
        existing.LastEditedByName = _session.Current.DisplayName;
        existing.LastEditedAt = now;
        existing.UpdatedAt = now;
        existing.SyncState = InitialSyncState(room);

        var secret = await EnsureRoomSecretExistsAsync(roomId);
        existing.Signature = SignatureService.ComputePaymentSignature(secret, existing);

        await _store.UpsertPaymentAsync(existing);
        await EnqueueIfCloudAsync(room, "Payment", existing.Id, SyncOperation.Upsert, existing);

        var diffJson = JsonSerializer.Serialize(new
        {
            reason = editReason.Trim(),
            before = beforeSnapshot,
            after = new
            {
                existing.FirstName,
                existing.LastName,
                existing.StudentNumber,
                existing.Purpose,
                existing.Amount,
                existing.PaymentMode,
                existing.ReferenceNumber
            }
        });

        await AppendAuditAsync(
            room,
            role,
            AuditActions.ReceiptEdited,
            existing.SectionId,
            existing.SectionName,
            existing.ReceiptNo,
            diffJson);

        return existing;
    }

    public async Task VoidPaymentAsync(string roomId, string paymentId, string reason)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var payment = await _store.GetPaymentByIdAsync(paymentId)
                      ?? throw new DomainRuleException("Receipt not found.");
        if (payment.IsVoided)
        {
            throw new DomainRuleException("This receipt is already voided.");
        }
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
        {
            throw new DomainRuleException("A void reason (at least 3 characters) is required.");
        }

        var now = DateTime.UtcNow.Ticks;
        payment.Status = PaymentStatus.Voided;
        payment.VoidReason = reason.Trim();
        payment.VoidedAt = now;
        payment.UpdatedAt = now;
        payment.SyncState = InitialSyncState(room);

        await _store.UpsertPaymentAsync(payment);
        await EnqueueIfCloudAsync(room, "Payment", payment.Id, SyncOperation.Void, payment);

        await AppendAuditAsync(
            room,
            role,
            AuditActions.PaymentVoided,
            payment.SectionId,
            payment.SectionName,
            payment.ReceiptNo,
            $"Voided receipt {payment.ReceiptNo} ({CurrencyFormatter.FormatPhp(payment.Amount)}) — Reason: {payment.VoidReason}");
    }

    public async Task<Expense> RecordExpenseAsync(
        string roomId,
        string sectionId,
        string title,
        decimal amount,
        ExpenseCategory category,
        string notes,
        bool paidFromCash,
        string? localProofPath = null)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var section = await _store.GetSectionAsync(sectionId)
                      ?? throw new DomainRuleException("Section folder not found.");
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainRuleException("Expense title is required.");
        }
        if (amount <= 0m)
        {
            throw new DomainRuleException("Expense amount must be greater than ₱0.00.");
        }

        var now = DateTime.UtcNow.Ticks;
        var expense = new Expense
        {
            RoomId = roomId,
            SectionId = sectionId,
            SectionName = section.Name,
            Title = title.Trim(),
            Amount = amount,
            Category = category,
            Notes = notes?.Trim() ?? string.Empty,
            PaidFromCash = paidFromCash,
            LocalProofPath = localProofPath,
            Status = ExpenseStatus.Active,
            ActorUserId = _session.Current.UserId,
            ActorName = _session.Current.DisplayName,
            ActorRole = role,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = InitialSyncState(room)
        };

        await _store.UpsertExpenseAsync(expense);
        await EnqueueIfCloudAsync(room, "Expense", expense.Id, SyncOperation.Upsert, expense);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.ExpenseRecorded,
            sectionId,
            section.Name,
            null,
            $"Recorded expense \"{expense.Title}\" ({CurrencyFormatter.FormatPhp(expense.Amount)}, {expense.Category}, PaidFromCash={expense.PaidFromCash})");

        return expense;
    }

    public async Task VoidExpenseAsync(string roomId, string expenseId, string reason)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var expense = await _store.GetExpenseByIdAsync(expenseId)
                      ?? throw new DomainRuleException("Expense not found.");
        if (expense.IsVoided)
        {
            throw new DomainRuleException("Expense is already voided.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainRuleException("A void reason is required.");
        }

        var now = DateTime.UtcNow.Ticks;
        expense.Status = ExpenseStatus.Voided;
        expense.VoidReason = reason.Trim();
        expense.VoidedAt = now;
        expense.UpdatedAt = now;
        expense.SyncState = InitialSyncState(room);

        await _store.UpsertExpenseAsync(expense);
        await EnqueueIfCloudAsync(room, "Expense", expense.Id, SyncOperation.Void, expense);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.ExpenseVoided,
            expense.SectionId,
            expense.SectionName,
            null,
            $"Voided expense \"{expense.Title}\" ({CurrencyFormatter.FormatPhp(expense.Amount)}) — Reason: {expense.VoidReason}");
    }

    public async Task<RosterStudent> AddRosterStudentAsync(
        string roomId,
        string sectionId,
        string firstName,
        string lastName,
        string? rawStudentNumber)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var section = await _store.GetSectionAsync(sectionId)
                      ?? throw new DomainRuleException("Section folder not found.");
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
        {
            throw new DomainRuleException("First and last name are required.");
        }

        var (snValid, normalizedSn, snErr) = PaymentValidationHelper.ValidateAndNormalizeStudentNumber(rawStudentNumber);
        if (!snValid)
        {
            throw new DomainRuleException(snErr!);
        }

        var now = DateTime.UtcNow.Ticks;
        var student = new RosterStudent
        {
            RoomId = roomId,
            SectionId = sectionId,
            FirstName = firstName.Trim(),
            LastName = lastName.Trim(),
            StudentNumber = normalizedSn,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = InitialSyncState(room)
        };

        await _store.UpsertRosterStudentAsync(student);
        await EnqueueIfCloudAsync(room, "RosterStudent", student.Id, SyncOperation.Upsert, student);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.RosterStudentAdded,
            sectionId,
            section.Name,
            null,
            $"Added student \"{student.FullName}\" to roster");
        return student;
    }

    public async Task RemoveRosterStudentAsync(string roomId, RosterStudent student)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        student.IsDeleted = true;
        student.UpdatedAt = DateTime.UtcNow.Ticks;
        student.SyncState = InitialSyncState(room);
        await _store.UpsertRosterStudentAsync(student);
        await EnqueueIfCloudAsync(room, "RosterStudent", student.Id, SyncOperation.Delete, student);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.RosterStudentRemoved,
            student.SectionId,
            null,
            null,
            $"Removed student \"{student.FullName}\" from roster");
    }

    public async Task<CashTurnover> SubmitCashTurnoverAsync(
        string roomId,
        IReadOnlyList<DenominationCount> denominations,
        string note)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId);
        var isGuest = _session.Current.Mode == AccountMode.Guest || room.IsLocalWorkspace;
        if (!isGuest)
        {
            var entitlements = await _store.GetEntitlementsAsync();
            var gate = _featureGate.Check(Feature.CashTurnoverApproval, _session.Current.Mode, entitlements, room);
            if (!gate.IsAllowed)
            {
                throw new DomainRuleException(gate.Message ?? "Account required.", gate);
            }
        }

        var payments = await _store.GetPaymentsByRoomAsync(roomId);
        var expenses = await _store.GetExpensesByRoomAsync(roomId);
        var turnovers = await _store.GetTurnoversByRoomAsync(roomId);

        var collectorId = _session.Current.UserId;
        var expected = CashTurnoverService.CalculateCollectorCashOnHand(roomId, collectorId, payments, expenses, turnovers);
        var counted = CashTurnoverService.SumDenominations(denominations);
        var variance = counted - expected;

        var unturnedPayments = CashTurnoverService.GetUnturnedCashPaymentsForCollector(roomId, collectorId, payments);
        var paymentIds = unturnedPayments.Select(p => p.Id).ToList();

        var now = DateTime.UtcNow.Ticks;
        var slipNo = SignatureService.GenerateTurnoverSlipNo(now);
        var turnover = new CashTurnover
        {
            RoomId = roomId,
            SlipNo = slipNo,
            CollectorId = collectorId,
            CollectorName = _session.Current.DisplayName,
            OwnerId = room.OwnerUserId,
            OwnerName = room.OwnerName,
            ExpectedAmount = expected,
            CountedAmount = counted,
            Variance = variance,
            DenominationsJson = CashTurnoverService.SerializeDenominations(denominations),
            PaymentIdsJson = JsonSerializer.Serialize(paymentIds),
            Note = note?.Trim() ?? string.Empty,
            Status = isGuest ? TurnoverStatus.ClosedDaySnapshot : TurnoverStatus.Submitted,
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = InitialSyncState(room)
        };

        var secret = await EnsureRoomSecretExistsAsync(roomId);
        turnover.Signature = SignatureService.ComputeTurnoverSignature(secret, turnover);

        await _store.UpsertTurnoverAsync(turnover);
        await EnqueueIfCloudAsync(room, "CashTurnover", turnover.Id, SyncOperation.Upsert, turnover);

        foreach (var p in unturnedPayments)
        {
            p.TurnoverId = turnover.Id;
            p.UpdatedAt = now;
            p.SyncState = InitialSyncState(room);
            await _store.UpsertPaymentAsync(p);
            await EnqueueIfCloudAsync(room, "Payment", p.Id, SyncOperation.Upsert, p);
        }

        var action = isGuest ? AuditActions.CashDayClosed : AuditActions.CashTurnoverSubmitted;
        await AppendAuditAsync(
            room,
            role,
            action,
            null,
            room.Name,
            turnover.SlipNo,
            $"{(isGuest ? "Closed day cash count" : "Submitted cash turnover")} {turnover.SlipNo}: Counted {CurrencyFormatter.FormatPhp(counted)} vs Expected {CurrencyFormatter.FormatPhp(expected)} (Variance {CurrencyFormatter.FormatPhp(variance)})");

        return turnover;
    }

    public async Task<CashTurnover> ResolveCashTurnoverAsync(
        string roomId,
        string turnoverId,
        bool confirm,
        decimal? ownerCountedAmount,
        string? noteOrDisputeReason)
    {
        var (room, role) = await RequireWriteAccessAsync(roomId, ownerOnly: true);
        var turnover = await _store.GetTurnoverByIdAsync(turnoverId)
                       ?? throw new DomainRuleException("Turnover record not found.");

        if (!confirm && string.IsNullOrWhiteSpace(noteOrDisputeReason))
        {
            throw new DomainRuleException("A dispute reason is required.");
        }

        var now = DateTime.UtcNow.Ticks;
        turnover.OwnerCountedAmount = ownerCountedAmount;
        turnover.Status = confirm ? TurnoverStatus.Confirmed : TurnoverStatus.Disputed;
        if (confirm)
        {
            turnover.OwnerResponseNote = noteOrDisputeReason?.Trim();
            turnover.ConfirmedAt = now;
        }
        else
        {
            turnover.DisputeReason = noteOrDisputeReason?.Trim();
        }
        turnover.UpdatedAt = now;
        turnover.SyncState = InitialSyncState(room);

        var secret = await EnsureRoomSecretExistsAsync(roomId);
        turnover.Signature = SignatureService.ComputeTurnoverSignature(secret, turnover);

        await _store.UpsertTurnoverAsync(turnover);
        await EnqueueIfCloudAsync(room, "CashTurnover", turnover.Id, SyncOperation.Upsert, turnover);

        await AppendAuditAsync(
            room,
            role,
            confirm ? AuditActions.CashTurnoverConfirmed : AuditActions.CashTurnoverDisputed,
            null,
            room.Name,
            turnover.SlipNo,
            $"{(confirm ? "Confirmed" : "Disputed")} turnover {turnover.SlipNo} ({CurrencyFormatter.FormatPhp(turnover.CountedAmount)})"
            + (string.IsNullOrWhiteSpace(noteOrDisputeReason) ? string.Empty : $" — {noteOrDisputeReason.Trim()}"));

        return turnover;
    }

    public async Task<QrVerificationResult> VerifyQrPayloadAsync(string rawPayload)
    {
        var trimmed = rawPayload?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new(QrVerificationVerdict.UnverifiedOrTampered, "Unverified / Empty QR", "No QR payload detected.");
        }

        if (trimmed.StartsWith("ROOM_INVITE|", StringComparison.OrdinalIgnoreCase))
        {
            var key = trimmed["ROOM_INVITE|".Length..].Trim().ToUpperInvariant();
            return new(QrVerificationVerdict.AuthenticAndValid, "Room Invite QR", $"Room Key: {key}", RoomInviteKey: key);
        }

        var rooms = await _store.GetRoomsAsync();
        var secrets = new List<string>();
        foreach (var r in rooms)
        {
            var sec = await _secretStore.GetAsync(SecretKeyForRoom(r.Id));
            if (!string.IsNullOrWhiteSpace(sec))
            {
                secrets.Add(sec);
            }
        }

        if (trimmed.StartsWith("TURNOVER|", StringComparison.OrdinalIgnoreCase))
        {
            var parts = trimmed.Split('|', 3);
            if (parts.Length < 3)
            {
                return new(QrVerificationVerdict.UnverifiedOrTampered, "Unverified / Invalid QR", "Malformed turnover QR payload.");
            }
            var slipNo = parts[1].Trim();
            var sig = parts[2].Trim();
            var turnover = await _store.GetTurnoverBySlipNoAsync(slipNo);
            if (turnover is null)
            {
                await LogVerificationFailureAsync(trimmed, $"Turnover slip {slipNo} not found locally.");
                return new(QrVerificationVerdict.UnverifiedOrTampered, "Unverified / Slip Not Found", $"Turnover slip \"{slipNo}\" was not found in your rooms.");
            }
            if (!SignatureService.VerifyTurnoverSignature(turnover, sig, secrets))
            {
                await LogVerificationFailureAsync(trimmed, $"HMAC mismatch for turnover {slipNo}.");
                return new(QrVerificationVerdict.UnverifiedOrTampered, "Tampered Turnover Slip", "HMAC-SHA256 signature verification failed.");
            }

            return new(
                turnover.Status == TurnoverStatus.Disputed ? QrVerificationVerdict.AuthenticButVoided : QrVerificationVerdict.AuthenticAndValid,
                turnover.Status == TurnoverStatus.Disputed ? "Authentic — Disputed Turnover" : "Authentic Turnover Slip",
                $"Slip {turnover.SlipNo} • {CurrencyFormatter.FormatPhp(turnover.CountedAmount)} • {turnover.Status}",
                Turnover: turnover);
        }

        if (!trimmed.Contains('|'))
        {
            await LogVerificationFailureAsync(trimmed, "Invalid QR delimiter.");
            return new(QrVerificationVerdict.UnverifiedOrTampered, "Unverified / Invalid QR Format", "This QR code is not a valid Payment Tracker receipt.");
        }

        var rParts = trimmed.Split('|', 2);
        var receiptNo = rParts[0].Trim();
        var scannedSig = rParts[1].Trim();

        var payment = await _store.GetPaymentByReceiptNoAsync(receiptNo);
        if (payment is null)
        {
            await LogVerificationFailureAsync(trimmed, $"Receipt {receiptNo} not found.");
            return new(QrVerificationVerdict.UnverifiedOrTampered, "Unverified / Receipt Not Found", $"Receipt \"{receiptNo}\" does not exist in local workspace records.");
        }

        if (!SignatureService.VerifyPaymentSignature(payment, scannedSig, secrets))
        {
            await LogVerificationFailureAsync(trimmed, $"HMAC mismatch for receipt {receiptNo}.");
            return new(QrVerificationVerdict.UnverifiedOrTampered, "Unverified / Tampered Receipt", "HMAC-SHA256 signature mismatch! This receipt may be altered or forged.", Payment: payment);
        }

        if (payment.IsVoided)
        {
            return new(
                QrVerificationVerdict.AuthenticButVoided,
                "Authentic but Voided",
                $"Signature is valid, but receipt {payment.ReceiptNo} was VOIDED: {payment.VoidReason}",
                Payment: payment);
        }

        return new(
            QrVerificationVerdict.AuthenticAndValid,
            "Authentic & Valid",
            $"HMAC-SHA256 verified • {payment.FullName} • {CurrencyFormatter.FormatPhp(payment.Amount)} ({payment.Status})",
            Payment: payment);
    }

    public async Task LogDuplicateBlockedAsync(string roomId, string sectionId, string sectionName, Payment existing)
    {
        var room = await _store.GetRoomAsync(roomId);
        if (room is null) return;
        var role = await GetCurrentUserRoleAsync(room);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.DuplicatePaymentBlocked,
            sectionId,
            sectionName,
            existing.ReceiptNo,
            $"Blocked duplicate payment for {existing.FullName} (Existing: {existing.ReceiptNo}, {CurrencyFormatter.FormatPhp(existing.Amount)})");
    }

    public async Task LogExcelExportedAsync(string roomId, string sectionId, string sectionName, string fileName)
    {
        var room = await _store.GetRoomAsync(roomId);
        if (room is null) return;
        var role = await GetCurrentUserRoleAsync(room);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.ExcelExported,
            sectionId,
            sectionName,
            null,
            $"Exported Excel ledger \"{fileName}\" for {sectionName}");
    }

    public async Task AppendCustomAuditAsync(
        Room room,
        string actionType,
        string? sectionId,
        string? sectionName,
        string? receiptNo,
        string details)
    {
        var role = await GetCurrentUserRoleAsync(room);
        await AppendAuditAsync(room, role, actionType, sectionId, sectionName, receiptNo, details);
    }

    private async Task LogVerificationFailureAsync(string rawPayload, string reason)
    {
        var roomId = _session.Current.ActiveRoomId;
        if (string.IsNullOrWhiteSpace(roomId)) return;
        var room = await _store.GetRoomAsync(roomId);
        if (room is null) return;
        var role = await GetCurrentUserRoleAsync(room);
        await AppendAuditAsync(
            room,
            role,
            AuditActions.QrVerificationFailed,
            null,
            room.Name,
            null,
            $"{reason} Payload: {(rawPayload.Length > 80 ? rawPayload[..80] : rawPayload)}");
    }

    private async Task AppendAuditAsync(
        Room room,
        RoomRole actorRole,
        string actionType,
        string? sectionId,
        string? sectionName,
        string? receiptNo,
        string details)
    {
        var now = DateTime.UtcNow.Ticks;
        var log = new AuditLog
        {
            RoomId = room.Id,
            SectionId = sectionId,
            SectionName = sectionName,
            ReceiptNo = receiptNo,
            ActionType = actionType,
            Details = details,
            ActorUserId = _session.Current.UserId,
            ActorName = _session.Current.DisplayName,
            ActorRole = actorRole,
            DeviceInfo = _deviceInfo.GetDeviceSummary(),
            CreatedAt = now,
            UpdatedAt = now,
            SyncState = InitialSyncState(room)
        };

        await _store.AppendAuditLogAsync(log);
        await EnqueueIfCloudAsync(room, "AuditLog", log.Id, SyncOperation.AppendAudit, log);
    }

    private SyncState InitialSyncState(Room room) =>
        _session.Current.Mode == AccountMode.Cloud && !room.IsLocalWorkspace
            ? SyncState.Pending
            : SyncState.LocalOnly;

    private async Task EnqueueIfCloudAsync<T>(Room room, string entityType, string entityId, SyncOperation op, T payload)
    {
        if (_session.Current.Mode != AccountMode.Cloud || room.IsLocalWorkspace)
        {
            return;
        }
        var now = DateTime.UtcNow.Ticks;
        await _store.EnqueueOutboxAsync(new SyncOutboxItem
        {
            RoomId = room.Id,
            EntityType = entityType,
            EntityId = entityId,
            Operation = op,
            PayloadJson = JsonSerializer.Serialize(payload),
            Attempts = 0,
            NextAttemptAt = now,
            CreatedAt = now
        });
    }
}
