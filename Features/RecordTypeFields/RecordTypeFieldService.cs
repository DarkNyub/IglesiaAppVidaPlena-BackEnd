using System.Text.RegularExpressions;

namespace IglesiaBackend.Features.RecordTypeFields;

/// <summary>
/// Servicio de negocio para campos dinámicos de formularios con validación estricta de tipos enteros y fórmulas.
/// Elimina el tipo DECIMAL, exige nombres snake_case válidos y protege la integridad referencial de las fórmulas.
/// </summary>
public class RecordTypeFieldService
{
    private static readonly HashSet<string> AllowedDataTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "STRING",
        "INT",
        "BOOL",
        "DATE",
        "IMAGE_GALLERY",
        "MEMBER_SELECTION",
        "FORMULA"
    };

    private static readonly Regex SnakeCaseRegex = new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled);
    private static readonly Regex FormulaVariableRegex = new(@"\[([a-zA-Z0-9_]+)\]", RegexOptions.Compiled);
    private static readonly Regex AllowedFormulaCharsRegex = new(@"^[\[\]a-zA-Z0-9_\s\+\-\*\/\(\)]+$", RegexOptions.Compiled);

    private readonly RecordTypeFieldRepository _repository;

    /// <summary>
    /// Inicializa el servicio inyectando el repositorio concreto de campos dinámicos.
    /// </summary>
    public RecordTypeFieldService(RecordTypeFieldRepository repository)
    {
        _repository = repository;
    }

    /// <summary>
    /// Retorna los campos activos de un formulario ordenados por FieldOrder.
    /// </summary>
    public async Task<List<RecordTypeFieldDto>> GetByRecordTypeAsync(int recordTypeId)
    {
        var entities = await _repository.GetByRecordTypeAsync(recordTypeId);
        return entities.Select(RecordTypeFieldMapper.ToDto).ToList();
    }

    /// <summary>
    /// Obtiene un campo dinámico por identificador o null si no existe.
    /// </summary>
    public async Task<RecordTypeFieldDto?> GetByIdAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        return entity == null ? null : RecordTypeFieldMapper.ToDto(entity);
    }

    /// <summary>
    /// Crea un campo validando tipo permitido, nombre snake_case, unicidad y referencias válidas si es FORMULA.
    /// </summary>
    public async Task<RecordTypeFieldDto> CreateAsync(RecordTypeFieldCreateUpdateDto dto)
    {
        NormalizeAndValidateSingleField(dto);

        var siblingFields = await _repository.GetByRecordTypeAsync(dto.RecordTypeId);
        if (siblingFields.Any(f => f.Name.Equals(dto.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ya existe un campo con la variable '{dto.Name}' en este formulario.");

        var simulatedSet = siblingFields
            .Select(f => (f.Name, f.DataType, f.IsFormula, f.FormulaExpression))
            .Append((dto.Name, dto.DataType, dto.IsFormula, dto.FormulaExpression))
            .ToList();

        ValidateFormulasAgainstSet(simulatedSet);

        var entity = new RecordTypeField
        {
            RecordTypeId = dto.RecordTypeId,
            Name = dto.Name,
            Label = dto.Label,
            DataType = dto.DataType,
            MemberSelectionLogic = dto.MemberSelectionLogic,
            IsFormula = dto.IsFormula,
            FormulaExpression = dto.FormulaExpression,
            IsRequired = dto.IsRequired,
            FieldOrder = dto.FieldOrder,
            IsActive = true
        };

        await _repository.AddAsync(entity);
        return RecordTypeFieldMapper.ToDto(entity);
    }

    /// <summary>
    /// Actualiza un campo garantizando que el cambio de nombre o tipo no rompa fórmulas hermanas del mismo formulario.
    /// </summary>
    public async Task<bool> UpdateAsync(int id, RecordTypeFieldCreateUpdateDto dto)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        NormalizeAndValidateSingleField(dto);

        var siblingFields = await _repository.GetByRecordTypeAsync(dto.RecordTypeId);
        if (siblingFields.Any(f => f.Id != id && f.Name.Equals(dto.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Ya existe otro campo con la variable '{dto.Name}' en este formulario.");

        var simulatedSet = siblingFields
            .Where(f => f.Id != id)
            .Select(f => (f.Name, f.DataType, f.IsFormula, f.FormulaExpression))
            .Append((dto.Name, dto.DataType, dto.IsFormula, dto.FormulaExpression))
            .ToList();

        ValidateFormulasAgainstSet(simulatedSet);

        RecordTypeFieldMapper.UpdateEntity(entity, dto);
        await _repository.UpdateAsync(entity);
        return true;
    }

    /// <summary>
    /// Elimina lógicamente un campo impidiendo borrar variables que aún estén referenciadas por una FORMULA activa.
    /// </summary>
    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _repository.GetByIdAsync(id);
        if (entity == null) return false;

        var siblingFields = await _repository.GetByRecordTypeAsync(entity.RecordTypeId);
        var remainingSet = siblingFields
            .Where(f => f.Id != id)
            .Select(f => (f.Name, f.DataType, f.IsFormula, f.FormulaExpression))
            .ToList();

        ValidateFormulasAgainstSet(remainingSet);

        entity.IsActive = false;
        await _repository.DeleteAsync(entity);
        return true;
    }

    /// <summary>
    /// Valida en bloque la colección completa de campos de un formulario antes de crearlo o sincronizarlo desde RecordTypeService.
    /// </summary>
    public static void ValidateFieldsCollection(List<RecordTypeFieldCreateUpdateDto> fields)
    {
        if (fields == null || fields.Count == 0)
            return;

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in fields)
        {
            NormalizeAndValidateSingleField(field);
            if (!seenNames.Add(field.Name))
                throw new InvalidOperationException($"La variable de campo '{field.Name}' está repetida dentro del formulario.");
        }

        var simulatedSet = fields
            .Select(f => (f.Name, f.DataType, f.IsFormula, f.FormulaExpression))
            .ToList();

        ValidateFormulasAgainstSet(simulatedSet);
    }

    /// <summary>
    /// Normaliza Name/Label/DataType y valida que no se use DECIMAL y que FORMULA cumpla sintaxis básica.
    /// </summary>
    private static void NormalizeAndValidateSingleField(RecordTypeFieldCreateUpdateDto dto)
    {
        dto.Name = (dto.Name ?? string.Empty).Trim().ToLowerInvariant();
        dto.Label = string.IsNullOrWhiteSpace(dto.Label) ? dto.Name : dto.Label.Trim();

        if (string.IsNullOrWhiteSpace(dto.Name) || !SnakeCaseRegex.IsMatch(dto.Name))
            throw new ArgumentException($"La variable '{dto.Name}' debe estar en snake_case (ej. total_personas), iniciando con letra minúscula.");

        var normalizedType = (dto.DataType ?? string.Empty).Trim().ToUpperInvariant();
        if (normalizedType == "TEXT") normalizedType = "STRING";

        if (normalizedType is "DECIMAL" or "FLOAT" or "DOUBLE" or "MONEY")
            throw new ArgumentException("El tipo DECIMAL está deshabilitado por regla de negocio (100% enteros). Use INT.");

        if (!AllowedDataTypes.Contains(normalizedType))
            throw new ArgumentException($"Tipo de dato '{dto.DataType}' no permitido. Tipos válidos: {string.Join(", ", AllowedDataTypes)}.");

        dto.DataType = normalizedType;
        dto.IsFormula = normalizedType == "FORMULA";

        if (dto.IsFormula)
        {
            dto.FormulaExpression = dto.FormulaExpression?.Trim();
            if (string.IsNullOrWhiteSpace(dto.FormulaExpression))
                throw new ArgumentException($"El campo de fórmula '{dto.Name}' debe incluir una expresión matemática.");

            if (!AllowedFormulaCharsRegex.IsMatch(dto.FormulaExpression))
                throw new ArgumentException($"La fórmula de '{dto.Name}' contiene caracteres o decimales no permitidos. Use únicamente variables [campo], enteros y operadores +, -, *, /, ().");

            if (!HasBalancedParentheses(dto.FormulaExpression))
                throw new ArgumentException($"La fórmula de '{dto.Name}' tiene paréntesis desbalanceados.");
        }
        else
        {
            dto.FormulaExpression = null;
        }

        if (dto.DataType != "MEMBER_SELECTION")
            dto.MemberSelectionLogic = null;
        else
            dto.MemberSelectionLogic = string.IsNullOrWhiteSpace(dto.MemberSelectionLogic)
                ? "NETWORK_LEADERS"
                : dto.MemberSelectionLogic.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Verifica que cada variable referenciada dentro de las fórmulas exista en el formulario y sea INT o FORMULA.
    /// </summary>
    private static void ValidateFormulasAgainstSet(
        List<(string Name, string DataType, bool IsFormula, string? FormulaExpression)> fields)
    {
        var numericFieldNames = fields
            .Where(f => f.DataType.Equals("INT", StringComparison.OrdinalIgnoreCase)
                     || f.DataType.Equals("FORMULA", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var field in fields.Where(f => f.IsFormula || f.DataType.Equals("FORMULA", StringComparison.OrdinalIgnoreCase)))
        {
            if (string.IsNullOrWhiteSpace(field.FormulaExpression))
                throw new ArgumentException($"El campo de fórmula '{field.Name}' debe tener una expresión definida.");

            var matches = FormulaVariableRegex.Matches(field.FormulaExpression);
            if (matches.Count == 0)
                throw new ArgumentException($"La fórmula de '{field.Name}' debe referenciar al menos una variable entre corchetes (ej. [adultos] + [ninos]).");

            foreach (Match match in matches)
            {
                var referencedName = match.Groups[1].Value;

                if (referencedName.Equals(field.Name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"La fórmula de '{field.Name}' no puede referenciarse a sí misma.");

                if (!numericFieldNames.Contains(referencedName))
                    throw new InvalidOperationException($"La fórmula de '{field.Name}' referencia '[{referencedName}]', que no existe o no es un campo numérico entero (INT/FORMULA).");
            }
        }
    }

    /// <summary>
    /// Comprueba que todos los paréntesis abiertos en una expresión de fórmula estén correctamente cerrados.
    /// </summary>
    private static bool HasBalancedParentheses(string expression)
    {
        int balance = 0;
        foreach (var ch in expression)
        {
            if (ch == '(') balance++;
            else if (ch == ')') balance--;

            if (balance < 0) return false;
        }
        return balance == 0;
    }
}