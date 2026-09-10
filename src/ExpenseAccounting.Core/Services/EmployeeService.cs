using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 社員マスタ (人事)。
///
/// 利用者マスタはログインと承認のための最小限の情報しか持たないので、
/// 生年月日・住所・給与などの人事情報はこちらに分けて持つ。
/// 所属や役職が変わったときは履歴を残し、いつ何が変わったかを追えるようにする。
/// </summary>
public sealed class EmployeeService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public EmployeeService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT e.EmployeeId, e.EmployeeNo, e.UserId, u.LoginId AS UserLoginId,
       e.LastName, e.FirstName, e.LastNameKana, e.FirstNameKana, e.Gender, e.BirthDate,
       e.DeptCode, d.DeptName, e.PositionCode, p.PositionName,
       ISNULL(p.Allowance, 0) AS PositionAllowance, ISNULL(p.IsManager, 0) AS IsManagerPosition,
       e.EmploymentType, e.Status, e.HireDate, e.RetireDate,
       e.PostalCode, e.Address, e.Phone, e.EmergencyName, e.EmergencyPhone,
       e.BasicSalary, e.CommuteAllowance, e.DependentCount, e.HasSpouse,
       e.HealthInsured, e.PensionInsured, e.EmploymentInsured, e.ResidentTax,
       e.Remarks, e.CreatedAt, e.UpdatedAt, e.RowVer
FROM dbo.m_employee e
INNER JOIN dbo.m_department d ON d.DeptCode = e.DeptCode
LEFT JOIN dbo.m_position p ON p.PositionCode = e.PositionCode
LEFT JOIN dbo.m_user u ON u.UserId = e.UserId";

    private static Employee Map(SqlDataReader r) => new()
    {
        EmployeeId = Database.GetInt(r, "EmployeeId"),
        EmployeeNo = Database.GetString(r, "EmployeeNo"),
        UserId = Database.GetIntOrNull(r, "UserId"),
        UserLoginId = Database.GetStringOrNull(r, "UserLoginId"),
        LastName = Database.GetString(r, "LastName"),
        FirstName = Database.GetString(r, "FirstName"),
        LastNameKana = Database.GetStringOrNull(r, "LastNameKana"),
        FirstNameKana = Database.GetStringOrNull(r, "FirstNameKana"),
        Gender = Database.GetStringOrNull(r, "Gender"),
        BirthDate = Database.GetDateOrNull(r, "BirthDate"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        PositionCode = Database.GetStringOrNull(r, "PositionCode"),
        PositionName = Database.GetStringOrNull(r, "PositionName"),
        PositionAllowance = Database.GetDecimal(r, "PositionAllowance"),
        IsManagerPosition = Database.GetBool(r, "IsManagerPosition"),
        EmploymentType = Database.GetString(r, "EmploymentType"),
        Status = Database.GetString(r, "Status"),
        HireDate = Database.GetDate(r, "HireDate"),
        RetireDate = Database.GetDateOrNull(r, "RetireDate"),
        PostalCode = Database.GetStringOrNull(r, "PostalCode"),
        Address = Database.GetStringOrNull(r, "Address"),
        Phone = Database.GetStringOrNull(r, "Phone"),
        EmergencyName = Database.GetStringOrNull(r, "EmergencyName"),
        EmergencyPhone = Database.GetStringOrNull(r, "EmergencyPhone"),
        BasicSalary = Database.GetDecimal(r, "BasicSalary"),
        CommuteAllowance = Database.GetDecimal(r, "CommuteAllowance"),
        DependentCount = Database.GetInt(r, "DependentCount"),
        HasSpouse = Database.GetBool(r, "HasSpouse"),
        HealthInsured = Database.GetBool(r, "HealthInsured"),
        PensionInsured = Database.GetBool(r, "PensionInsured"),
        EmploymentInsured = Database.GetBool(r, "EmploymentInsured"),
        ResidentTax = Database.GetDecimal(r, "ResidentTax"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Employee> Search(EmployeeFilter f) => _db.Query(Select + @"
WHERE (@Dept IS NULL OR e.DeptCode = @Dept)
  AND (@Status IS NULL OR e.Status = @Status)
  AND (@Type IS NULL OR e.EmploymentType = @Type)
  AND (@Keyword IS NULL
       OR e.EmployeeNo LIKE @Keyword
       OR e.LastName + e.FirstName LIKE @Keyword
       OR ISNULL(e.LastNameKana, N'') + ISNULL(e.FirstNameKana, N'') LIKE @Keyword)
ORDER BY e.EmployeeNo;",
        Map,
        ("@Dept", f.DeptCode), ("@Status", f.Status), ("@Type", f.EmploymentType),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    public Employee? Get(int employeeId)
    {
        var e = _db.QueryFirst(Select + " WHERE e.EmployeeId = @Id;", Map, ("@Id", employeeId));
        if (e is null) return null;

        e.FixedPays = ListFixedPays(employeeId);
        return e;
    }

    /// <summary>ログインしている利用者に対応する社員。給与明細の自己参照に使う。</summary>
    public Employee? GetByUserId(int userId) =>
        _db.QueryFirst(Select + " WHERE e.UserId = @Id;", Map, ("@Id", userId));

    /// <summary>給与計算の対象になる社員 (在籍者のみ)。</summary>
    public List<Employee> ListPayrollTargets()
    {
        var list = _db.Query(Select + " WHERE e.Status = @Active ORDER BY e.EmployeeNo;",
            Map, ("@Active", Codes.EmpActive));

        foreach (var e in list) e.FixedPays = ListFixedPays(e.EmployeeId);
        return list;
    }

    public List<Position> ListPositions(bool activeOnly = true) => _db.Query(@"
SELECT PositionCode, PositionName, Allowance, IsManager, DisplayOrder, IsActive
FROM dbo.m_position
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, PositionCode;",
        r => new Position
        {
            PositionCode = Database.GetString(r, "PositionCode"),
            PositionName = Database.GetString(r, "PositionName"),
            Allowance = Database.GetDecimal(r, "Allowance"),
            IsManager = Database.GetBool(r, "IsManager"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, ("@ActiveOnly", activeOnly));

    public List<EmployeeHistory> ListHistory(int employeeId) => _db.Query(@"
SELECT h.HistoryId, h.EmployeeId, h.EventDate, h.EventType,
       h.DeptCode, d.DeptName, h.PositionCode, p.PositionName,
       h.BasicSalary, h.Description, h.CreatedAt, h.CreatedByUserId, u.UserName AS CreatedByName
FROM dbo.t_employee_history h
LEFT JOIN dbo.m_department d ON d.DeptCode = h.DeptCode
LEFT JOIN dbo.m_position p ON p.PositionCode = h.PositionCode
LEFT JOIN dbo.m_user u ON u.UserId = h.CreatedByUserId
WHERE h.EmployeeId = @Id
ORDER BY h.EventDate DESC, h.HistoryId DESC;",
        r => new EmployeeHistory
        {
            HistoryId = Database.GetInt(r, "HistoryId"),
            EmployeeId = Database.GetInt(r, "EmployeeId"),
            EventDate = Database.GetDate(r, "EventDate"),
            EventType = Database.GetString(r, "EventType"),
            DeptCode = Database.GetStringOrNull(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            PositionCode = Database.GetStringOrNull(r, "PositionCode"),
            PositionName = Database.GetStringOrNull(r, "PositionName"),
            BasicSalary = Database.GetDecimalOrNull(r, "BasicSalary"),
            Description = Database.GetStringOrNull(r, "Description"),
            CreatedAt = Database.GetDate(r, "CreatedAt"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
            CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        }, ("@Id", employeeId));

    public List<EmployeePay> ListFixedPays(int employeeId) => _db.Query(@"
SELECT ep.EmployeePayId, ep.EmployeeId, ep.PayItemCode, pi.PayItemName, pi.ItemType,
       ep.Amount, ep.ValidFrom, ep.ValidTo, ep.Remarks
FROM dbo.m_employee_pay ep
INNER JOIN dbo.m_pay_item pi ON pi.PayItemCode = ep.PayItemCode
WHERE ep.EmployeeId = @Id
ORDER BY pi.DisplayOrder, ep.PayItemCode;",
        r => new EmployeePay
        {
            EmployeePayId = Database.GetInt(r, "EmployeePayId"),
            EmployeeId = Database.GetInt(r, "EmployeeId"),
            PayItemCode = Database.GetString(r, "PayItemCode"),
            PayItemName = Database.GetStringOrNull(r, "PayItemName"),
            ItemType = Database.GetStringOrNull(r, "ItemType"),
            Amount = Database.GetDecimal(r, "Amount"),
            ValidFrom = Database.GetDateOrNull(r, "ValidFrom"),
            ValidTo = Database.GetDateOrNull(r, "ValidTo"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", employeeId));

    public List<PayItem> ListPayItems(bool activeOnly = true) => _db.Query(@"
SELECT PayItemCode, PayItemName, ItemType, CalcType, IsTaxable, IsInsuranceBase, IsOvertimeBase,
       AccountCode, DisplayOrder, IsActive
FROM dbo.m_pay_item
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, PayItemCode;",
        r => new PayItem
        {
            PayItemCode = Database.GetString(r, "PayItemCode"),
            PayItemName = Database.GetString(r, "PayItemName"),
            ItemType = Database.GetString(r, "ItemType"),
            CalcType = Database.GetString(r, "CalcType"),
            IsTaxable = Database.GetBool(r, "IsTaxable"),
            IsInsuranceBase = Database.GetBool(r, "IsInsuranceBase"),
            IsOvertimeBase = Database.GetBool(r, "IsOvertimeBase"),
            AccountCode = Database.GetStringOrNull(r, "AccountCode"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, ("@ActiveOnly", activeOnly));

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public List<ValidationIssue> Validate(Employee e)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(e.EmployeeNo))
            issues.Add(new ValidationIssue(true, "社員番号", "社員番号を入力してください。"));

        if (string.IsNullOrWhiteSpace(e.LastName) || string.IsNullOrWhiteSpace(e.FirstName))
            issues.Add(new ValidationIssue(true, "氏名", "姓と名を入力してください。"));

        if (string.IsNullOrWhiteSpace(e.DeptCode))
            issues.Add(new ValidationIssue(true, "所属", "所属部門を選んでください。"));

        if (e.BasicSalary < 0 || e.CommuteAllowance < 0 || e.ResidentTax < 0)
            issues.Add(new ValidationIssue(true, "金額", "金額にマイナスは指定できません。"));

        if (e.RetireDate is { } rd && rd.Date < e.HireDate.Date)
            issues.Add(new ValidationIssue(true, "退職日", "退職日は入社日以降にしてください。"));

        if (e.Status == Codes.EmpRetired && e.RetireDate is null)
            issues.Add(new ValidationIssue(true, "退職日", "退職の社員には退職日を入力してください。"));

        if (e.Status != Codes.EmpRetired && e.RetireDate is not null)
            issues.Add(new ValidationIssue(false, "退職日", "退職日が入っていますが、在籍状況が退職になっていません。"));

        if (e.BirthDate is { } bd && bd.Date > DateTime.Today)
            issues.Add(new ValidationIssue(true, "生年月日", "生年月日が未来の日付になっています。"));

        if (e.IsPayrollTarget && e.BasicSalary <= 0 && e.EmploymentType != Codes.EmpPart)
            issues.Add(new ValidationIssue(false, "基本給", "基本給が 0 円です。給与計算では支給が発生しません。"));

        if (e.BirthDate is null)
            issues.Add(new ValidationIssue(false, "生年月日", "生年月日が未入力です。介護保険料の判定ができません。"));

        return issues;
    }

    public int Save(User actor, Employee e)
    {
        RequirePermission(actor);

        var errors = Validate(e).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(x => $"[{x.Target}] {x.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            var dup = Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.m_employee WHERE EmployeeNo = @No AND EmployeeId <> @Id;",
                ("@No", e.EmployeeNo.Trim()), ("@Id", e.EmployeeId));

            if (Convert.ToInt32(dup) > 0)
                throw new BusinessException($"社員番号 {e.EmployeeNo} は既に使われています。");

            if (e.UserId is { } uid)
            {
                var dupUser = Database.Scalar(con, tx,
                    "SELECT COUNT(*) FROM dbo.m_employee WHERE UserId = @U AND EmployeeId <> @Id;",
                    ("@U", uid), ("@Id", e.EmployeeId));

                if (Convert.ToInt32(dupUser) > 0)
                    throw new BusinessException("この利用者は既に別の社員に紐づいています。");
            }

            var ps = new (string, object?)[]
            {
                ("@No", e.EmployeeNo.Trim()), ("@UserId", e.UserId),
                ("@LastName", e.LastName.Trim()), ("@FirstName", e.FirstName.Trim()),
                ("@LastKana", Trim(e.LastNameKana)), ("@FirstKana", Trim(e.FirstNameKana)),
                ("@Gender", Trim(e.Gender)), ("@Birth", e.BirthDate?.Date),
                ("@Dept", e.DeptCode), ("@Position", Trim(e.PositionCode)),
                ("@Type", e.EmploymentType), ("@Status", e.Status),
                ("@Hire", e.HireDate.Date), ("@Retire", e.RetireDate?.Date),
                ("@Postal", Trim(e.PostalCode)), ("@Address", Trim(e.Address)), ("@Phone", Trim(e.Phone)),
                ("@EmName", Trim(e.EmergencyName)), ("@EmPhone", Trim(e.EmergencyPhone)),
                ("@Basic", e.BasicSalary), ("@Commute", e.CommuteAllowance),
                ("@Dep", e.DependentCount), ("@Spouse", e.HasSpouse),
                ("@Health", e.HealthInsured), ("@Pension", e.PensionInsured),
                ("@EmpIns", e.EmploymentInsured), ("@ResTax", e.ResidentTax),
                ("@Remarks", Trim(e.Remarks)), ("@User", actor.UserId),
            };

            if (e.EmployeeId == 0)
            {
                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.m_employee
 (EmployeeNo, UserId, LastName, FirstName, LastNameKana, FirstNameKana, Gender, BirthDate,
  DeptCode, PositionCode, EmploymentType, Status, HireDate, RetireDate,
  PostalCode, Address, Phone, EmergencyName, EmergencyPhone,
  BasicSalary, CommuteAllowance, DependentCount, HasSpouse,
  HealthInsured, PensionInsured, EmploymentInsured, ResidentTax, Remarks,
  CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.EmployeeId
VALUES
 (@No, @UserId, @LastName, @FirstName, @LastKana, @FirstKana, @Gender, @Birth,
  @Dept, @Position, @Type, @Status, @Hire, @Retire,
  @Postal, @Address, @Phone, @EmName, @EmPhone,
  @Basic, @Commute, @Dep, @Spouse,
  @Health, @Pension, @EmpIns, @ResTax, @Remarks,
  @User, @User);", ps);

                e.EmployeeId = Convert.ToInt32(id);

                // 入社の記録を自動で残す
                AddHistoryInternal(con, tx, actor, e.EmployeeId, e.HireDate, Codes.HrHire,
                    e.DeptCode, e.PositionCode, e.BasicSalary, "入社");

                AuditService.Log(con, tx, actor, "EMPLOYEE_CREATED", "EMPLOYEE",
                    e.EmployeeId.ToString(), $"{e.EmployeeNo} {e.FullName}");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx, @"
SELECT DeptCode, PositionCode, BasicSalary, Status, RowVer
FROM dbo.m_employee WITH (UPDLOCK) WHERE EmployeeId = @Id;",
                    r => new
                    {
                        Dept = r.GetString(0),
                        Position = r.IsDBNull(1) ? null : r.GetString(1),
                        Basic = r.GetDecimal(2),
                        Status = r.GetString(3),
                        RowVer = (byte[])r[4],
                    }, ("@Id", e.EmployeeId))
                    ?? throw new BusinessException("対象の社員が見つかりません。");

                if (e.RowVer is not null && !cur.RowVer.SequenceEqual(e.RowVer))
                    throw new BusinessException("他の利用者がこの社員を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.m_employee
SET EmployeeNo = @No, UserId = @UserId, LastName = @LastName, FirstName = @FirstName,
    LastNameKana = @LastKana, FirstNameKana = @FirstKana, Gender = @Gender, BirthDate = @Birth,
    DeptCode = @Dept, PositionCode = @Position, EmploymentType = @Type, Status = @Status,
    HireDate = @Hire, RetireDate = @Retire,
    PostalCode = @Postal, Address = @Address, Phone = @Phone,
    EmergencyName = @EmName, EmergencyPhone = @EmPhone,
    BasicSalary = @Basic, CommuteAllowance = @Commute, DependentCount = @Dep, HasSpouse = @Spouse,
    HealthInsured = @Health, PensionInsured = @Pension, EmploymentInsured = @EmpIns,
    ResidentTax = @ResTax, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE EmployeeId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", e.EmployeeId) }).ToArray());

                // 所属・役職・基本給・在籍状況が変わったら履歴に残す
                RecordChange(con, tx, actor, e, cur.Dept, cur.Position, cur.Basic, cur.Status);

                AuditService.Log(con, tx, actor, "EMPLOYEE_UPDATED", "EMPLOYEE",
                    e.EmployeeId.ToString(), $"{e.EmployeeNo} {e.FullName}");
            }

            SaveFixedPays(con, tx, e);
            return e.EmployeeId;
        });
    }

    /// <summary>更新前後を比べ、意味のある変更だけを履歴にする。</summary>
    private static void RecordChange(SqlConnection con, SqlTransaction tx, User actor, Employee e,
        string oldDept, string? oldPosition, decimal oldBasic, string oldStatus)
    {
        var today = DateTime.Today;

        if (e.Status != oldStatus)
        {
            var type = e.Status switch
            {
                Codes.EmpRetired => Codes.HrRetire,
                Codes.EmpLeave => Codes.HrLeave,
                _ when oldStatus == Codes.EmpLeave => Codes.HrReturn,
                _ => Codes.HrTransfer,
            };

            var date = type == Codes.HrRetire && e.RetireDate is { } rd ? rd : today;
            AddHistoryInternal(con, tx, actor, e.EmployeeId, date, type, e.DeptCode, e.PositionCode,
                null, $"{Codes.EmployeeStatusName(oldStatus)} → {Codes.EmployeeStatusName(e.Status)}");
        }

        if (!string.Equals(e.DeptCode, oldDept, StringComparison.OrdinalIgnoreCase))
        {
            AddHistoryInternal(con, tx, actor, e.EmployeeId, today, Codes.HrTransfer,
                e.DeptCode, e.PositionCode, null, "所属の変更");
        }

        if (!string.Equals(e.PositionCode, oldPosition, StringComparison.OrdinalIgnoreCase))
        {
            // 役職手当の大小で昇格・降格を分ける
            var newAllow = e.PositionAllowance;
            var oldAllow = oldPosition is null ? 0m : Convert.ToDecimal(Database.Scalar(con, tx,
                "SELECT ISNULL(MAX(Allowance), 0) FROM dbo.m_position WHERE PositionCode = @P;",
                ("@P", oldPosition)));

            AddHistoryInternal(con, tx, actor, e.EmployeeId, today,
                newAllow >= oldAllow ? Codes.HrPromote : Codes.HrDemote,
                e.DeptCode, e.PositionCode, null, "役職の変更");
        }

        if (e.BasicSalary != oldBasic)
        {
            AddHistoryInternal(con, tx, actor, e.EmployeeId, today, Codes.HrSalary,
                null, null, e.BasicSalary, $"基本給 {oldBasic:#,0} 円 → {e.BasicSalary:#,0} 円");
        }
    }

    private static void SaveFixedPays(SqlConnection con, SqlTransaction tx, Employee e)
    {
        Database.Execute(con, tx,
            "DELETE FROM dbo.m_employee_pay WHERE EmployeeId = @Id;", ("@Id", e.EmployeeId));

        foreach (var p in e.FixedPays.Where(p => !string.IsNullOrWhiteSpace(p.PayItemCode)))
        {
            Database.Execute(con, tx, @"
INSERT INTO dbo.m_employee_pay (EmployeeId, PayItemCode, Amount, ValidFrom, ValidTo, Remarks)
VALUES (@Id, @Code, @Amount, @From, @To, @Remarks);",
                ("@Id", e.EmployeeId), ("@Code", p.PayItemCode), ("@Amount", p.Amount),
                ("@From", p.ValidFrom?.Date), ("@To", p.ValidTo?.Date), ("@Remarks", Trim(p.Remarks)));
        }
    }

    /// <summary>人事異動を手で追加する (発令日をさかのぼって登録できる)。</summary>
    public int AddHistory(User actor, EmployeeHistory h)
    {
        RequirePermission(actor);

        if (h.EmployeeId == 0)
            throw new BusinessException("対象の社員を選んでください。");

        return _db.InTransaction((con, tx) =>
            AddHistoryInternal(con, tx, actor, h.EmployeeId, h.EventDate, h.EventType,
                h.DeptCode, h.PositionCode, h.BasicSalary, h.Description));
    }

    private static int AddHistoryInternal(SqlConnection con, SqlTransaction tx, User actor,
        int employeeId, DateTime date, string type, string? dept, string? position,
        decimal? basicSalary, string? description)
    {
        var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_employee_history
 (EmployeeId, EventDate, EventType, DeptCode, PositionCode, BasicSalary, Description, CreatedByUserId)
OUTPUT INSERTED.HistoryId
VALUES (@Id, @Date, @Type, @Dept, @Position, @Basic, @Desc, @User);",
            ("@Id", employeeId), ("@Date", date.Date), ("@Type", type),
            ("@Dept", Trim(dept)), ("@Position", Trim(position)), ("@Basic", basicSalary),
            ("@Desc", Trim(description)), ("@User", actor.UserId));

        return Convert.ToInt32(id);
    }

    public void DeleteHistory(User actor, int historyId)
    {
        RequirePermission(actor);
        _db.Execute("DELETE FROM dbo.t_employee_history WHERE HistoryId = @Id;", ("@Id", historyId));
    }

    /// <summary>社員を削除する。給与計算や手配に使われていれば消さない。</summary>
    public void Delete(User actor, int employeeId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var used = Convert.ToInt32(Database.Scalar(con, tx, @"
SELECT (SELECT COUNT(*) FROM dbo.t_payroll_detail WHERE EmployeeId = @Id)
     + (SELECT COUNT(*) FROM dbo.t_assignment WHERE EmployeeId = @Id)
     + (SELECT COUNT(*) FROM dbo.t_withholding_slip WHERE EmployeeId = @Id);",
                ("@Id", employeeId)));

            if (used > 0)
                throw new BusinessException("給与計算・人員手配・源泉徴収票で使われているため削除できません。退職に変更してください。");

            var name = Database.Scalar(con, tx,
                "SELECT EmployeeNo FROM dbo.m_employee WHERE EmployeeId = @Id;", ("@Id", employeeId));

            Database.Execute(con, tx, "DELETE FROM dbo.m_employee WHERE EmployeeId = @Id;", ("@Id", employeeId));

            AuditService.Log(con, tx, actor, "EMPLOYEE_DELETED", "EMPLOYEE",
                employeeId.ToString(), name?.ToString() ?? "");
        });
    }

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>個人情報を扱うため、部門長・経理・役員・管理者だけに開放する。</summary>
    public static void RequirePermission(User actor)
    {
        if (actor.RoleCode is Codes.RoleManager or Codes.RoleAccounting
                           or Codes.RoleExecutive or Codes.RoleAdmin) return;

        throw new BusinessException("社員情報の登録・変更は部門長・経理・役員・システム管理者だけが行えます。");
    }

    public static bool CanEdit(User actor) =>
        actor.RoleCode is Codes.RoleManager or Codes.RoleAccounting
                       or Codes.RoleExecutive or Codes.RoleAdmin;
}
